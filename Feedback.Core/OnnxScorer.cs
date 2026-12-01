using Microsoft.ML.OnnxRuntime;
namespace Feedback.Core;
public sealed class OnnxScorer : IScorer
{
    private readonly InferenceSession session;
    public OnnxScorer(string modelPath)
    {
        session = new InferenceSession(modelPath);
        try
        {
            if (!session.InputMetadata.TryGetValue(ModelSchema.InputName, out NodeMetadata? input)
                || !input.Dimensions.SequenceEqual(new[] { 1, ModelSchema.FeatureCount })
                || !session.OutputMetadata.ContainsKey(ModelSchema.OutputName))
                throw new InvalidDataException("Имена или размеры входа модели не совпадают с заданием.");
        }
        catch { session.Dispose(); throw; }
    }
    public float Predict(float[] features)
    {
        // Длина входа всегда равна числу признаков подготовленной модели.
        if (features is null || features.Length != ModelSchema.FeatureCount)
            throw new ArgumentException($"Признаков должно быть {ModelSchema.FeatureCount}.");

        // OrtValue представляет массив вместе с размерностями 1 × 79.
        using OrtValue input = OrtValue.CreateTensorValueFromMemory(
            features, new long[] { 1, ModelSchema.FeatureCount });
        using RunOptions options = new RunOptions();

        // Вход передаётся под именем features, запрашивается выход probability.
        using IDisposableReadOnlyCollection<OrtValue> outputs = session.Run(
            options,
            new[] { ModelSchema.InputName },
            new[] { input },
            new[] { ModelSchema.OutputName });

        // Единственное число читается до освобождения результата.
        return outputs[0].GetTensorDataAsSpan<float>()[0];
    }
    public void Dispose() => session.Dispose();
}
