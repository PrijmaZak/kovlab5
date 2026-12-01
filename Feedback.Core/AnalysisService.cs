using System.Diagnostics;
namespace Feedback.Core;
public sealed class AnalysisService : IDisposable
{
    private const int LearnDelayMilliseconds = 100;

    private readonly string assets;
    private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    private TextFeatures? features;
    private IScorer? onnx;
    private IScorer? mlNet;
    private bool disposed;
    public AnalysisService(string assetsFolder) => assets = assetsFolder;
    private IScorer GetScorer(EngineKind kind)
    {
        string path = Path.Combine(assets, "Sentiment.onnx");
        if (kind == EngineKind.OnnxRuntime) return onnx ??= new OnnxScorer(path);
        return mlNet ??= new MlNetScorer(path);
    }
    public async Task<List<PredictionRecord>> AnalyzeAsync(string[] texts, EngineKind kind,
        bool observationMode, IProgress<WorkProgress>? progress, CancellationToken token)
    {
        // Пустой набор отклоняется до каких-либо обращений к модели.
        if (texts is null || texts.Length == 0)
            throw new ArgumentException("Передайте хотя бы один отзыв.");

        // Один PredictionEngine защищён от одновременного использования.
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            // Подготовка и вызовы выполняются вне потока интерфейса.
            return await Task.Run(() => AnalyzeCore(texts, kind, observationMode, progress, token), token)
                .ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private List<PredictionRecord> AnalyzeCore(string[] texts, EngineKind kind,
        bool observationMode, IProgress<WorkProgress>? progress, CancellationToken token)
    {
        // Словарь читается один раз и используется для всех отзывов.
        TextFeatures preparer = features ??= new TextFeatures(Path.Combine(assets, "Vocabulary.json"));
        IScorer scorer = GetScorer(kind);
        string engineName = kind == EngineKind.OnnxRuntime ? "ONNX Runtime" : "ML.NET";
        int total = texts.Length;

        // Результаты текущего запуска собираются отдельно от истории интерфейса.
        var records = new List<PredictionRecord>(total);

        for (int i = 0; i < texts.Length; i++)
        {
            // Отмена замечается перед обработкой каждого отзыва.
            token.ThrowIfCancellationRequested();

            PreparedText input = preparer.Prepare(texts[i]);

            // Измеряется только вызов Predict: без сеанса, подготовки и задержки.
            Stopwatch watch = Stopwatch.StartNew();
            float p = scorer.Predict(input.Features);
            watch.Stop();

            // Готовый вызов модели не получает токен: проверка выполняется после него.
            token.ThrowIfCancellationRequested();

            // Некорректное значение модели не превращается в результат.
            if (!float.IsFinite(p) || p < 0f || p > 1f)
                throw new InvalidDataException("Модель вернула недопустимую вероятность.");

            records.Add(new PredictionRecord
            {
                Text = texts[i],
                Normalized = input.Normalized,
                KnownWords = string.Join(", ", input.KnownWords),
                Engine = engineName,
                Label = p >= 0.5f ? "Позитив" : "Негатив",
                PositiveProbability = p,
                InferenceMilliseconds = watch.Elapsed.TotalMilliseconds
            });

            // Прогресс относится к числу законченных вызовов.
            progress?.Report(new WorkProgress { Done = records.Count, Total = total });

            // Учебная задержка делает отмену наблюдаемой и не входит в время Predict.
            if (observationMode && i + 1 < texts.Length)
            {
                token.WaitHandle.WaitOne(LearnDelayMilliseconds);
                token.ThrowIfCancellationRequested();
            }
        }

        // Последняя проверка перед публикацией готового списка.
        token.ThrowIfCancellationRequested();
        return records;
    }

    // Вызывать только после завершения ожидаемой операции.
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        onnx?.Dispose(); mlNet?.Dispose(); gate.Dispose();
    }
}
