using System.Text.Json;
namespace Feedback.Core;
public sealed class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string path;
    public HistoryStore(string historyPath) => path = historyPath;
    public static void Validate(List<PredictionRecord>? rows)
    {
        if (rows is null) throw new InvalidDataException("В истории отсутствует список.");
        foreach (PredictionRecord? row in rows)
        {
            if (row is null || string.IsNullOrWhiteSpace(row.Text)
                || (row.Engine != "ONNX Runtime" && row.Engine != "ML.NET")
                || !float.IsFinite(row.PositiveProbability)
                || row.PositiveProbability < 0 || row.PositiveProbability > 1
                || !double.IsFinite(row.InferenceMilliseconds) || row.InferenceMilliseconds < 0
                || row.Label != (row.PositiveProbability >= 0.5f ? "Позитив" : "Негатив"))
                throw new InvalidDataException("В истории есть неверная запись.");
        }
    }
    public async Task<List<PredictionRecord>> LoadAsync(CancellationToken token)
    {
        // При отсутствии первого сохранения возвращается пустая история.
        if (!File.Exists(path))
            return new List<PredictionRecord>();

        // Чтение выполняется асинхронно, проверка — до возврата списка.
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read,
            FileShare.Read, bufferSize: 4096, FileOptions.Asynchronous);
        List<PredictionRecord>? rows = await JsonSerializer
            .DeserializeAsync<List<PredictionRecord>>(stream, JsonOptions, token)
            .ConfigureAwait(false);

        // Повреждённая копия отклоняется целиком: прежние данные не трогаются.
        Validate(rows);
        return rows!;
    }
    public async Task SaveAsync(List<PredictionRecord> snapshot, CancellationToken token)
    {
        // Отмена до начала записи не должна портить прежнее сохранение.
        token.ThrowIfCancellationRequested();

        // Сначала проверяется весь снимок, затем выполняется запись.
        Validate(snapshot);

        string? directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
            throw new InvalidDataException("Не указана папка истории.");
        Directory.CreateDirectory(directory);

        // Временная копия создаётся рядом с готовым сохранением.
        string temporary = path + ".tmp-" + Path.GetRandomFileName().Replace(".", string.Empty);
        try
        {
            await using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, bufferSize: 4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, JsonOptions, token)
                    .ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }

            // После успешной записи проверяем токен и только затем заменяем готовую копию.
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            // Ошибка очистки не должна скрывать исходный отказ записи.
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
