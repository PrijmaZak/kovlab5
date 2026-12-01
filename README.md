# Feedback — лабораторная работа № 5

«Отзывы о заездах»: интерактивное приложение, которое определяет тональность короткого
отзыва о тренировочном заезде одной и той же подготовленной моделью через два пути —
ONNX Runtime и ML.NET — в двух версиях интерфейса: Windows Forms и .NET MAUI.

Модель уже обучена: логистическая регрессия по 79 бинарным признакам словаря
(`Assets/Sentiment.onnx`, `Assets/Vocabulary.json`). Обучать ничего не требуется.

## Возможности

- подготовка признаков: нижний регистр, замена «ё», слова `[a-zа-я]+`, ровно 79 чисел;
  повтор слова не увеличивает признак; пустой и незнакомый ввод отклоняется;
- один отзыв или набор из 24 учебных фраз (`Assets/Checks.json`);
- выбор средства вычисления: ONNX Runtime или ML.NET — выходы совпадают с допуском
  0,00001 (ML.NET использует тот же ONNX Runtime);
- фоновый анализ без блокировки интерфейса: `Task.Run`, `SemaphoreSlim(1,1)`,
  отмена по `CancellationToken` на границах отзывов, прогресс `Progress<WorkProgress>`;
- время `InferenceMilliseconds` измеряется только вокруг `Predict`;
- режим наблюдения (100 мс на отзыв) делает отмену наглядной и не входит в измерения;
- история в JSON: полная проверка, асинхронное чтение, временная копия и одна замена
  `File.Move`; отмена или ошибка не портят прежние данные;
- независимая кнопка «Проверить отклик» работает во время операции;
- версия MAUI (Windows Machine) использует ту же `FeedbackViewModel`.

## Требования

- Windows 10/11 x64;
- .NET SDK 10 (net10.0 / net10.0-windows / net10.0-windows10.0.19041.0);
- для Feedback.Maui — рабочая нагрузка .NET MAUI.

Зависимости: `Microsoft.ML` 5.0.0, `Microsoft.ML.OnnxTransformer` 5.0.0,
`Microsoft.ML.OnnxRuntime` 1.31.0, `Microsoft.Maui.Controls` 10.0.110.

## Сборка и запуск

```powershell
dotnet build Feedback.sln
dotnet run --project Feedback.WinForms
dotnet run --project Feedback.Maui -f net10.0-windows10.0.19041.0
dotnet run --project Checks      # 41 автоматическая проверка
dotnet run --project ModelProbe  # один вызов модели: «Позитив: 73,9 %»
```

## Учебные ресурсы (Assets)

| Файл | Назначение |
| --- | --- |
| `Sentiment.onnx` | подготовленная модель (вход features 1×79, выход probability 1×1) |
| `Vocabulary.json` | упорядоченный словарь из 79 слов |
| `Checks.json` | 24 проверочные фразы с ожидаемым классом и вероятностью |
| `BrokenModel.onnx` | намеренно неверная модель — для проверки отказа |
| `BrokenHistory.json` | повреждённая история — для проверки отказа чтения |
| `EmptyHistory.json` | корректная пустая история |

История WinForms хранится в `%LOCALAPPDATA%\RaceFeedback.WinForms\history.json`,
история MAUI — в `%LOCALAPPDATA%\Feedback.Maui\Feedback.Maui\Data\history.json`.

## Состав решения

```
Feedback.sln
Feedback.Core/        общая библиотека
  TextFeatures.cs      нормализация, слова, 79 признаков
  OnnxScorer.cs        InferenceSession, OrtValue, чтение probability
  MlNetScorer.cs       ApplyOnnxModel, PredictionEngine
  AnalysisService.cs  фоновая обработка, отмена, прогресс, время Predict
  FeedbackViewModel.cs состояние операции, команды, публикация истории
  HistoryStore.cs      проверка, чтение, временная копия записи
  AsyncCommand.cs      команды для интерфейсов
  Models.cs            схема модели и записи
Feedback.WinForms/    версия Windows Forms
Feedback.Maui/         версия .NET MAUI (Windows Machine)
Checks/                41 автоматическая проверка
ModelProbe/            пример одного вызова модели
AwaitDemo/             учебный пример ожидания
Assets/                модель, словарь, наборы и ошибочные ресурсы
docs/ЛР5_Отчет.docx    отчёт по работе
docs/images/           снимки экранов и данные серий
```

## Отчёт

`docs/ЛР5_Отчет.docx`: цель, средства, архитектура, реализация с фрагментами кода,
снимки обеих версий, таблицы 41 автоматической и 24 пользовательских проверок,
фактические сравнительные серии ONNX/ML.NET и WinForms/MAUI, ответы на контрольные
вопросы и выводы.
