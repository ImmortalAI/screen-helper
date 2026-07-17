# AGENTS.md — Screen Helper

Гид по кодовой базе для правок. Приложение: по глобальному хоткею делает снимок
**всего экрана**, сразу шлёт его в установленный `claude` CLI и показывает ответ в
оверлее, **невидимом на записи экрана**.

Стек: **C# / .NET 8 / WPF** (+ WinForms только ради `NotifyIcon`). Платформа:
**Windows 10 2004+ / Windows 11** (нужен `WDA_EXCLUDEFROMCAPTURE`). Собирается и
запускается только под Windows — на macOS/Linux не компилируется (WPF Windows-only).

Зависимости (обе — чистый WPF, без дочерних HWND): **Markdig** (парсер Markdown, только AST)
и **WpfMath** (рендер LaTeX; тянет за собой `XamlMath.Shared` транзитивно).

---

## Три требования, вокруг которых построено всё

1. **Невидимость на записи.** Каждый оверлей помечается
   `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)` — виден пользователю, но
   исключён из захвата (OBS/Teams/Zoom/Win+G/PrintScreen).
2. **Скриншот без нашего UI.** Перед снимком закрывается предыдущая карточка ответа,
   так что наш интерфейс не попадает в картинку, уходящую в Claude.
3. **«Не создавать окон».** Формально окна есть (иначе флаг на HWND не поставить), но
   это безрамочные topmost-HUD: без заголовка, без панели задач, без Alt+Tab.

---

## Карта файлов

```
src/ScreenHelper/
  App.xaml(.cs)            Точка входа. ShutdownMode=OnExplicitShutdown (живёт в трее).
  AppController.cs         ★ Оркестратор: трей, хоткей, весь сценарий. Начинать чтение отсюда.
  Settings.cs              config.json в %APPDATA%\ScreenHelper. Дефолты на всё (в т.ч. промпт).
  app.manifest             PerMonitorV2 DPI + asInvoker + supportedOS Win10/11.

  Native/
    NativeMethods.cs       Голые P/Invoke + константы (WDA, MOD_*, SM_*VIRTUALSCREEN, WS_EX_*).
    WindowShield.cs        Apply(window): исключение из захвата + WS_EX_TOOLWINDOW.
    HotKey.cs              struct: парсинг "Ctrl+Shift+Space" -> (модификаторы, VK, Display).
    HotKeyManager.cs       Регистрация хоткея через невидимый HwndSource, событие Pressed.

  Capture/
    ScreenCapture.cs       Снимок всего виртуального экрана (GDI) + сохранение в PNG.

  Claude/
    ClaudeClient.cs        Запуск `claude -p`, промпт через stdin, чтение stdout, таймаут.

  Ui/
    ResultWindow           Карточка: спиннер загрузки -> ответ/ошибка. Без кнопки закрытия;
                           авто-исчезает через AutoHideSeconds (деф. 5 с), если мышь не наведена.
    Rendering/
      MarkdownFlowRenderer Markdig AST -> WPF FlowDocument (тёмная тема). Точка входа
                           Render(md) / RenderError(msg).
      MathRenderer         LaTeX -> Geometry -> DrawingImage, залитый нашей кистью.
      LatexDelimiters      \(..\) / \[..\] -> $..$ / $$..$$ перед парсингом.
```

★ = главный файл. Почти любая правка логики начинается с `AppController.cs`.

> Модуль выделения области (`RegionSelectWindow`) удалён — теперь всегда снимается весь
> экран и сразу отправляется.

---

## Алгоритм (полный поток по нажатию хоткея)

Точка входа сценария — `AppController.RunCaptureFlow()` (`async void`, всегда на UI-потоке
через `Dispatcher.Invoke`). Триггеры: хоткей, двойной клик по трею, пункт меню «Сделать
скриншот» — все зовут один и тот же метод.

1. **`CloseResultWindow()`** — закрываем предыдущую карточку ответа, чтобы она не попала в
   новый снимок (её HWND исключён из захвата, но перестраховываемся).
2. **`ScreenCapture.CaptureVirtualScreen()`** — `Graphics.CopyFromScreen` по метрикам
   `SM_*VIRTUALSCREEN` (все мониторы, физические пиксели, т.к. процесс DPI-aware). Bitmap
   сохраняется в `%TEMP%\ScreenHelper\shot_<timestamp>.png` через `SavePng` и сразу
   освобождается (`using`).
3. **`ShowLoadingWindow()`** — новая `ResultWindow` со спиннером, сохраняется в `_resultWindow`.
4. **`QueryClaudeAsync(window, ...)`** → `ClaudeClient.AskAsync(prompt, workDir)`:
   промпт (`PromptTemplate` с подстановкой `{FILE}` = имя файла) уходит в stdin, ответ
   читается из stdout. Рабочая папка процесса = каталог со скриншотом.
5. **Показ результата:** если `window.IsLoaded` (карточку не закрыли/не заменили) —
   `window.ShowResult(...)` либо `window.ShowError(...)`. PNG удаляется в `finally`.
   `ShowResult` прогоняет ответ через `MarkdownFlowRenderer.Render` и кладёт `FlowDocument`
   в `ResultView`. Ошибки — всегда простой текст (`RenderError`), не Markdown.
6. **Авто-исчезновение:** `ShowResult/ShowError` запускают в `ResultWindow` таймер на
   `AutoHideSeconds` (деф. 5 с); по истечении окно само закрывается. Таймер на паузе, пока
   мышь над карточкой. `AutoHideSeconds <= 0` — окно висит до `Esc`.

---

## Ключевые инварианты и «почему так» (не сломать при правках)

- **Порядок «закрыть старую карточку → снять экран» нельзя менять.** `CloseResultWindow()`
  идёт до `CaptureVirtualScreen()`, иначе прошлый ответ засветится в новом снимке.

- **`WindowShield.Apply(this)` вызывается в `SourceInitialized`**, не раньше — до этого
  момента HWND ещё не существует и `SetWindowDisplayAffinity` не на что ставить. Любое новое
  видимое окно ДОЛЖНО вызывать `WindowShield.Apply`, иначе оно будет видно на записи.

- **Промпт идёт через stdin, не как аргумент.** `claude -p` читает промпт из stdin (проверено).
  Так мы избегаем кавычек/переносов/экранирования. `{FILE}` — только имя файла; Claude читает
  его Read-tool'ом относительно рабочей папки процесса. Поэтому `WorkingDirectory` = каталог
  со скриншотом обязателен.

- **`--allowed-tools Read` обязателен** (в `Settings.ClaudeExtraArgs`). Без него Claude в
  режиме `-p` не имеет права прочитать картинку и не сможет ничего запросить интерактивно.

- **Windows-запуск через `cmd.exe /c`.** На Windows `claude` — это `.cmd`-шим, который
  `UseShellExecute=false` не находит напрямую. Флаги без пробелов, промпт в stdin — поэтому
  кавычить нечего. На не-Windows зовём исполняемый файл напрямую (для отладки; прод — Windows).

- **UTF-8 на всех потоках** (`StandardInput/Output/ErrorEncoding`) — промпт и ответ на русском.

- **Тред-модель:** хоткей (`WM_HOTKEY` в `HwndSource`), события трея (`NotifyIcon`) и весь UI
  — на одном STA UI-потоке; его message loop крутит WPF Dispatcher (он же пампит сообщения
  скрытого окна `NotifyIcon`). `await` в `AskAsync` не блокирует UI (истинно асинхронное
  ожидание процесса) — спиннер крутится всё время запроса.

- **Гонка при повторном хоткее во время запроса** закрыта тем, что каждый ответ привязан к
  своей `ResultWindow` (локальная `window`), а не к общему полю. Проверка `window.IsLoaded`
  перед показом отсекает случай, когда карточку уже закрыли/заменили.

- **Авто-исчезновение (`ResultWindow`):** `DispatcherTimer` с задержкой из настроек
  (`Settings.AutoHideSeconds`, по умолчанию 5 с) передаётся в конструктор `ResultWindow` через
  `AppController.DismissDelay()`. Таймер запускается ТОЛЬКО в `ShowResult/ShowError` (не во время
  загрузки, иначе окно закроется до ответа). `MouseEnter` останавливает, `MouseLeave` перезапускает,
  в `Tick` дополнительно проверяется `IsMouseOver` (страховка). Значение `<= 0` отключает
  авто-скрытие (`_dismissTimer == null`) — закрыть можно только `Esc`. `DismissDelay()` санитайзит
  NaN/Infinity и ограничивает максимум (защита от переполнения `TimeSpan`).

---

## Рендер Markdown / LaTeX (инварианты)

- **Только чистый WPF. Не тащить сюда WebView2 / CefSharp / любой `HwndHost`.** Две причины:
  (1) `AllowsTransparency="True"` (наша скруглённая карточка) несовместим с HwndHost-контентом
  из-за WPF airspace; (2) `WDA_EXCLUDEFROMCAPTURE` ставится на наш HWND, а браузерный контрол
  рендерит в отдельном процессе — гарантия невидимости на записи становится негарантией.
  Markdig+WpfMath рисуют средствами самого WPF, поэтому исключение из захвата продолжает работать.

- **Формулы через `RenderToGeometry`, а не через `FormulaControl`.** `Geometry` не несёт цвета,
  поэтому мы заливаем её нашей кистью (`GeometryDrawing(foreground, null, geometry)`) и получаем
  светлые формулы на тёмной карточке. Готовый `FormulaControl` так покрасить нельзя.

- **Порядок веток в `ConvertBlock` значим.** `MathBlock : FencedCodeBlock : CodeBlock`, поэтому
  `MathBlock` обязан идти ДО `CodeBlock` — иначе формулы отрендерятся как блок кода.
  Аналогично в `AddInline`: `MdContainerInline` идёт ПОСЛЕДНИМ, т.к. `EmphasisInline` и
  `LinkInline` тоже наследуют `ContainerInline`.

- **Алиасы обязательны.** WPF и Markdig оба определяют `Block`, `Inline`, `Table`, `TableRow`,
  `TableCell`. В `MarkdownFlowRenderer` типы Markdig импортируются через `using MdBlock = ...`
  и т.п., а `System.Windows.Documents` — обычным using. Не «упрощать» это.

- **Всё падает мягко.** `MathRenderer.TryRender` возвращает `null` на любой ошибке парсинга
  (LLM регулярно выдаёт неподдерживаемый LaTeX) → вызывающий показывает исходник формулы.
  `MarkdownFlowRenderer.Render` при исключении отдаёт ответ простым текстом. Ответ пользователя
  не должен теряться никогда.

- **Копирование отдаёт исходный Markdown**, а не отрендеренный текст (`_resultText` в
  `ResultWindow`) — так его удобнее вставлять в другое место.

- **`FlowDocument.TextAlignment = Left`** задаётся явно: дефолт WPF — `Justify`, и текст выглядит
  рвано. `PagePadding = 0`, иначе появляются лишние поля.

- **Промпт просит `$...$` / `$$...$$`** (Markdig понимает только их). `LatexDelimiters` дополнительно
  конвертирует `\(..\)` / `\[..\]`, пропуская содержимое ``` -фенсов и не трогая `\\[2pt]`
  (негативный lookbehind) — это перевод строки в LaTeX, а не начало формулы.

---

## Где что менять (частые задачи)

| Задача | Файл(ы) |
|---|---|
| Дефолтный хоткей / промпт / аргументы CLI / таймаут | `Settings.cs` |
| Формат/логика вызова claude (флаги, стриминг, output-format) | `Claude/ClaudeClient.cs` |
| Внешний вид карточки, копирование, позиция | `Ui/ResultWindow.xaml(.cs)` |
| Время видимости окна ответа (`AutoHideSeconds`) | `Settings.cs` (+ `AppController.DismissDelay`) |
| Стили Markdown (цвета, отступы, шрифты), поддержка новых элементов | `Ui/Rendering/MarkdownFlowRenderer.cs` |
| Размер/цвет формул (`InlineMathScale`, `DisplayMathScale`) | `Ui/Rendering/MarkdownFlowRenderer.cs`, `MathRenderer.cs` |
| Пункты меню трея, иконка, балуны | `AppController.cs` (SetupTray, CreateTrayIcon) |
| Новые P/Invoke / константы | `Native/NativeMethods.cs` |
| Логика захвата экрана / DPI / мультимонитор | `Capture/ScreenCapture.cs` |
| Порядок шагов всего сценария | `AppController.RunCaptureFlow` / `QueryClaudeAsync` |

**Добавляете новое видимое окно?** Обязательно: `WindowStyle=None`, `ShowInTaskbar=False`,
`Topmost=True`, и `SourceInitialized += (_,_) => WindowShield.Apply(this)`. Иначе оно
засветится на записи и в Alt+Tab.

---

## Ограничения (известные)

- `WDA_EXCLUDEFROMCAPTURE` — только Win10 2004+; иначе fallback `WDA_MONITOR`.
- `ResultWindow` позиционируется по `SystemParameters.WorkArea` (рабочая область основного
  монитора, DIP) — правый нижний угол.
- При изменении дефолтного промпта уже существующий `%APPDATA%\ScreenHelper\config.json`
  не перезаписывается — правьте файл вручную или удалите его для регенерации.

---

## Сборка / запуск

```powershell
dotnet run --project src/ScreenHelper/ScreenHelper.csproj -c Release          # запуск (иконка в трее)
dotnet publish src/ScreenHelper/ScreenHelper.csproj -c Release -r win-x64 `    # одиночный .exe
  --self-contained false -p:PublishSingleFile=true -o publish
```

Проверка окружения:  `claude --version` , затем `claude -p "скажи: готово"` .
Первый раз — авторизоваться через интерактивный `claude`.
