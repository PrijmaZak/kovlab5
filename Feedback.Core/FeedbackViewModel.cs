using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
namespace Feedback.Core;
public sealed class FeedbackViewModel : INotifyPropertyChanged
{
    private readonly AnalysisService service;
    private readonly HistoryStore store;
    private readonly string assets;
    private CancellationTokenSource? active;
    private Task pending = Task.CompletedTask;
    private bool closed;
    private string inputText = "Управление удобное и понятное";
    private string status = "Введите отзыв или запустите набор из 24 примеров.";
    private string result = "Результат пока не получен";
    private string debugText = "";
    private int progress;
    private int ping;
    private bool isDirty;
    private bool cancelRequested;
    public FeedbackViewModel(string assetsFolder, string historyPath)
    {
        assets = assetsFolder; service = new AnalysisService(assets); store = new HistoryStore(historyPath);
        AnalyzeCommand = new AsyncCommand(AnalyzeOneAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(InputText), Error);
        BatchCommand = new AsyncCommand(AnalyzeBatchAsync, () => !IsBusy, Error);
        SaveCommand = new AsyncCommand(SaveAsync, () => !IsBusy, Error);
        LoadCommand = new AsyncCommand(LoadAsync, () => !IsBusy && !IsDirty, Error);
        CancelCommand = new SimpleCommand(Cancel, () => IsBusy && !cancelRequested);
        PingCommand = new SimpleCommand(Ping, () => !closed);
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null)
    { if (!closed) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
    public ObservableCollection<PredictionRecord> History { get; } = new();
    public string InputText { get => inputText; set { inputText = value ?? ""; Changed(); Refresh(); } }
    public string Status { get => status; private set { status = value; Changed(); } }
    public string Result { get => result; private set { result = value; Changed(); } }
    public string DebugText { get => debugText; private set { debugText = value; Changed(); } }
    public int Progress { get => progress; private set { progress = value; Changed(); Changed(nameof(ProgressFraction)); } }
    public double ProgressFraction => Progress / 100.0;
    public bool IsBusy => active is not null;
    public bool CanEdit => !IsBusy;
    public bool IsDirty { get => isDirty; private set { isDirty = value; Changed(); Changed(nameof(SaveState)); Refresh(); } }
    public string SaveState => IsDirty ? "Есть несохранённые результаты" : "История сохранена";
    public string CountText => $"В истории: {History.Count}";
    public string PingText => $"Отклик: {ping}";
    public EngineKind Engine { get; set; } = EngineKind.OnnxRuntime;
    public bool ObservationMode { get; set; }
    public string EngineName
    {
        get => Engine == EngineKind.OnnxRuntime ? "ONNX Runtime" : "ML.NET";
        set { Engine = value == "ML.NET" ? EngineKind.MlNet : EngineKind.OnnxRuntime; Changed(); }
    }
    public List<string> Engines { get; } = new() { "ONNX Runtime", "ML.NET" };
    public AsyncCommand AnalyzeCommand { get; }
    public AsyncCommand BatchCommand { get; }
    public AsyncCommand SaveCommand { get; }
    public AsyncCommand LoadCommand { get; }
    public SimpleCommand CancelCommand { get; }
    public SimpleCommand PingCommand { get; }
    private void Refresh()
    {
        AnalyzeCommand?.Refresh(); BatchCommand?.Refresh(); SaveCommand?.Refresh(); LoadCommand?.Refresh();
        CancelCommand?.Refresh(); Changed(nameof(IsBusy)); Changed(nameof(CanEdit));
    }
    private void Error(Exception error) => Status = "Ошибка: " + error.Message;
    public void Ping() { ping++; Changed(nameof(PingText)); }
    public void Cancel()
    {
        if (active is null || cancelRequested) return;
        cancelRequested = true; active.Cancel();
        Status = "Отмена запрошена. Ожидаем завершения текущего вызова."; Refresh();
    }
    public Task AnalyzeOneAsync()
    {
        if (IsBusy || closed) return Task.CompletedTask;
        pending = AnalyzeAsync(new[] { InputText }, null); return pending;
    }
    public Task AnalyzeBatchAsync()
    {
        if (IsBusy || closed) return Task.CompletedTask;
        pending = AnalyzeAsync(null, Path.Combine(assets, "Checks.json")); return pending;
    }
    private async Task AnalyzeAsync(string[]? texts, string? samplesPath)
    {
        // Состояние операции создаётся заново для каждого запуска.
        CancellationTokenSource current = new CancellationTokenSource();
        active = current; cancelRequested = false; Progress = 0; Refresh();

        // Параметры фиксируются до await: интерфейс недоступен для изменений во время работы.
        EngineKind engine = Engine;
        bool observation = ObservationMode;

        // Для набора тексты читаются из Checks.json.
        if (texts is null)
        {
            Status = "Чтение набора примеров...";
            try
            {
                await using FileStream stream = new(samplesPath!, FileMode.Open, FileAccess.Read,
                    FileShare.Read, bufferSize: 4096, FileOptions.Asynchronous);
                List<Sample>? samples = await JsonSerializer
                    .DeserializeAsync<List<Sample>>(stream, (JsonSerializerOptions?)null, current.Token);
                texts = (samples ?? []).Select(s => s.Text).ToArray();
            }
            finally { }
        }

        // Прогресс публикуется только для текущего запуска.
        var progress = new Progress<WorkProgress>(p =>
        {
            if (!ReferenceEquals(active, current) || cancelRequested)
                return;
            Progress = p.Percent;
            Status = $"Анализ: {p.Done} из {p.Total}";
        });

        Status = texts.Length == 1
            ? $"Анализ отзыва ({(engine == EngineKind.OnnxRuntime ? "ONNX Runtime" : "ML.NET")})..."
            : $"Анализ набора из {texts.Length} отзывов...";

        try
        {
            // Вычисление выполняется вне потока интерфейса.
            List<PredictionRecord> records = await service.AnalyzeAsync(
                texts, engine, observation, progress, current.Token);

            // Последняя проверка перед публикацией результата.
            current.Token.ThrowIfCancellationRequested();
            if (closed) return;

            // Результаты добавляются в историю только после полного успеха.
            foreach (PredictionRecord row in records)
                History.Add(row);
            Changed(nameof(CountText));
            IsDirty = true;

            PredictionRecord last = records[^1];
            Result = last.Summary;
            DebugText = $"Нормализованный текст: {last.Normalized}"
                + $"\nИзвестные слова: {last.KnownWords}"
                + $"\nВход модели: 1 × {ModelSchema.FeatureCount}";
            Status = $"Анализ завершён: {records.Count} "
                + (records.Count == 1 ? "результат" : "результатов") + ".";
        }
        catch (OperationCanceledException)
        {
            Status = "Анализ отменён. История не изменена.";
        }
        catch (ArgumentException ex)
        {
            // Пустой ввод и незнакомые слова — понятный отказ без изменения истории.
            Status = "Отказ: " + ex.Message;
        }
        catch (Exception ex)
        {
            Error(ex);
        }
        finally
        {
            active = null; current.Dispose(); Refresh();
        }
    }
    public Task SaveAsync()
    {
        if (IsBusy || closed) return Task.CompletedTask;
        pending = SaveCoreAsync(); return pending;
    }
    private async Task SaveCoreAsync()
    {
        CancellationTokenSource current = new CancellationTokenSource(); active = current; cancelRequested = false; Progress = 0; Refresh();
        List<PredictionRecord> snapshot = History.ToList();
        Status = "Сохранение истории...";
        try { await store.SaveAsync(snapshot, current.Token); IsDirty = false; Status = "История сохранена."; }
        catch (OperationCanceledException) { Status = "Сохранение отменено."; }
        catch (Exception ex) { Error(ex); }
        finally { active = null; current.Dispose(); Refresh(); }
    }
    public Task LoadAsync()
    {
        if (IsBusy || closed) return Task.CompletedTask;
        if (IsDirty) { Status = "Сначала сохраните новые результаты."; return Task.CompletedTask; }
        pending = LoadCoreAsync(); return pending;
    }
    private async Task LoadCoreAsync()
    {
        CancellationTokenSource current = new CancellationTokenSource(); active = current; cancelRequested = false; Progress = 0; Refresh();
        Status = "Чтение истории...";
        try
        {
            List<PredictionRecord> loaded = await store.LoadAsync(current.Token);
            current.Token.ThrowIfCancellationRequested();
            if (closed) return;
            History.Clear(); foreach (PredictionRecord row in loaded) History.Add(row);
            Changed(nameof(CountText)); IsDirty = false; Status = "История загружена.";
        }
        catch (OperationCanceledException) { Status = "Чтение отменено. История не изменена."; }
        catch (Exception ex) { Error(ex); }
        finally { active = null; current.Dispose(); Refresh(); }
    }
    public async Task ShutdownAsync()
    {
        closed = true; active?.Cancel();
        try { await pending.ConfigureAwait(false); }
        catch (Exception ex) { status = "Завершение после ошибки: " + ex.Message; }
        finally { service.Dispose(); }
    }
}
