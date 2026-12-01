using System.Text.Json;
using System.Text.RegularExpressions;
namespace Feedback.Core;
public sealed class TextFeatures
{
    private readonly string[] vocabulary;
    public TextFeatures(string vocabularyPath)
    {
        vocabulary = JsonSerializer.Deserialize<string[]>(File.ReadAllText(vocabularyPath))
            ?? throw new InvalidDataException("Словарь отсутствует.");
        if (vocabulary.Length != ModelSchema.FeatureCount || vocabulary.Any(string.IsNullOrWhiteSpace)
            || vocabulary.Distinct(StringComparer.Ordinal).Count() != vocabulary.Length)
            throw new InvalidDataException("Словарь не соответствует подготовленной модели.");
    }
    public PreparedText Prepare(string text)
    {
        // Пустая строка и одни пробелы не передаются модели.
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Введите текст отзыва.");

        // Нормализация: нижний регистр и замена «ё» на «е».
        string lowered = text.ToLowerInvariant().Replace('ё', 'е');

        // Выделение групп русских или латинских букв.
        string[] words = Regex.Matches(lowered, "[a-zа-я]+")
            .Select(match => match.Value)
            .ToArray();

        // Признаки строятся в порядке словаря: 1 — слово есть, 0 — нет.
        // Повтор слова не увеличивает значение: признак бинарный.
        var features = new float[vocabulary.Length];
        var known = new List<string>();
        for (int i = 0; i < vocabulary.Length; i++)
        {
            bool present = words.Contains(vocabulary[i]);
            features[i] = present ? 1f : 0f;
            if (present)
                known.Add(vocabulary[i]);
        }

        // Если модель не знает ни одного слова, анализ невозможен.
        if (known.Count == 0)
            throw new ArgumentException("В отзыве нет известных модели слов.");

        return new PreparedText
        {
            Normalized = lowered,
            Words = words,
            KnownWords = known.ToArray(),
            Features = features
        };
    }
}
