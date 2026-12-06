# AGENTS.md — Screen Helper

Гид по кодовой базе для правок. Приложение: по глобальному хоткею делает снимок
**всего экрана**, сразу передаёт его в выбранный Claude CLI, Codex CLI или OMP
и показывает ответ в оверлее, **невидимом на записи экрана**.

Стек: **C# / .NET 10 LTS / WPF** (+ WinForms только ради `NotifyIcon`). Для сборки
нужен .NET 10 SDK; для опубликованного `win-x64` `.exe` без SDK — .NET Desktop Runtime 10 x64.
Приложение запускается только на Windows: Windows 11 или Windows 10 21H2 LTSC/Enterprise
из [списка поддерживаемых ОС для .NET 10](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows).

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

  Providers/
    ScreenshotProviders.cs   Контракт и выбор провайдера из настроек.
    ClaudeClient.cs          Запуск `claude -p` с доступом к Read.
    CodexClient.cs           Запуск `codex exec` с PNG как вложением.
    OmpClient.cs             Проверка модели и запуск `omp -p` с вложением `@файл`.
    CliProcess.cs            Асинхронный запуск CLI, stdout/stderr и таймаут.
    CliWorker.cs             Служебный запуск CLI после привязки к Windows Job Object.

  Ui/
    ResultWindow           Карточка со спиннером; ответ рендерится из Markdown,
                           ошибка остаётся текстом; `AutoHideSeconds` задаёт таймер.
    Rendering/             Markdown AST → WPF FlowDocument, формулы → WPF DrawingImage.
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
4. **`IScreenshotProvider.AskAsync(filePath, prompt)`**: промпт (`PromptTemplate`
   с подстановкой `{FILE}` = имя файла) уходит в stdin, ответ читается из stdout.
   Рабочая папка процесса = каталог со скриншотом.
5. **Показ результата:** если `window.IsLoaded` (карточку не закрыли/не заменили) —
   `window.ShowResult(...)` либо `window.ShowError(...)`. PNG удаляется в `finally`.
6. **Авто-исчезновение:** `ShowResult/ShowError` запускают таймер `AutoHideSeconds`
   (5 с по умолчанию, 0 отключает). Таймер на паузе, пока мышь над карточкой.

---

## Ключевые инварианты и «почему так» (не сломать при правках)

- **Порядок «закрыть старую карточку → снять экран» нельзя менять.** `CloseResultWindow()`
  идёт до `CaptureVirtualScreen()`, иначе прошлый ответ засветится в новом снимке.

- **`WindowShield.Apply(this)` вызывается в `SourceInitialized`**, не раньше — до этого
  момента HWND ещё не существует и `SetWindowDisplayAffinity` не на что ставить. Любое новое
  видимое окно ДОЛЖНО вызывать `WindowShield.Apply`, иначе оно будет видно на записи.

- **Ответ рендерится нативным WPF, без HTML/XAML от модели и дочерних HWND.**
  Внешние картинки не загружаются; кликабельны только HTTP(S)-ссылки. Кнопка
  копирует исходный Markdown, а диагностика CLI всегда отображается простым текстом.

- **Промпт идёт через stdin, не как аргумент.** `{FILE}` — только имя файла:
  Claude читает его Read-tool'ом, Codex получает через `--image`, OMP — через
  `@файл`. `WorkingDirectory` должен быть каталогом со скриншотом.

- **`--allowed-tools Read` обязателен** (в `Settings.ClaudeExtraArgs`). Без него Claude в
  режиме `-p` не имеет права прочитать картинку и не сможет ничего запросить интерактивно.

- **Запуск на Windows:** `ClaudeClient` использует `cmd.exe /c` для поддержки
  npm-шимов; `CodexClient` запускает нативный `codex.exe` напрямую, с
  `--skip-git-repo-check`, песочницей `read-only` и `--ephemeral`.
  `OmpClient` запускает нативный `omp.exe` с `--no-tools` и `--no-session`.

- **UTF-8 на всех потоках** (`StandardInput/Output/ErrorEncoding`) — промпт и ответ на русском.

- **Тред-модель:** хоткей (`WM_HOTKEY` в `HwndSource`), события трея (`NotifyIcon`) и весь UI
  — на одном STA UI-потоке; его message loop крутит WPF Dispatcher (он же пампит сообщения
  скрытого окна `NotifyIcon`). `await` в `AskAsync` не блокирует UI (истинно асинхронное
  ожидание процесса) — спиннер крутится всё время запроса.

- **Гонка при повторном хоткее во время запроса** закрыта тем, что каждый ответ привязан к
  своей `ResultWindow` (локальная `window`), а не к общему полю. Проверка `window.IsLoaded`
  перед показом отсекает случай, когда карточку уже закрыли/заменили.

- **Авто-исчезновение (`ResultWindow`):** `DispatcherTimer` запускается только после
  результата или ошибки. `MouseEnter` останавливает таймер, `MouseLeave` перезапускает.
  В `Tick` дополнительно проверяется `IsMouseOver`. `Esc` закрывает карточку сразу.

---

## Где что менять (частые задачи)

| Задача | Файл(ы) |
|---|---|
| Дефолтный хоткей / промпт / аргументы CLI / таймаут | `Settings.cs` |
| Выбор и запуск провайдеров, флаги CLI | `Providers/` |
| Внешний вид карточки, форматирование, копирование и таймер | `Ui/ResultWindow.xaml(.cs)`, `Ui/Rendering/` |
| Пункты меню трея, иконка, балуны | `AppController.cs` (SetupTray, CreateTrayIcon) |
| Новые P/Invoke / константы | `Native/NativeMethods.cs` |
| Логика захвата экрана / DPI / мультимонитор | `Capture/ScreenCapture.cs` |
| Порядок шагов всего сценария | `AppController.RunCaptureFlow` |

**Добавляете новое видимое окно?** Обязательно: `WindowStyle=None`, `ShowInTaskbar=False`,
`Topmost=True`, и `SourceInitialized += (_,_) => WindowShield.Apply(this)`. Иначе оно
засветится на записи и в Alt+Tab.

---

## Ограничения (известные)

- `WDA_EXCLUDEFROMCAPTURE` доступен с Windows 10 2004 (build 19041); fallback
  `WDA_MONITOR`. Минимум для флага не определяет поддержку ОС в .NET 10.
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

Установка, вход и проверка провайдеров: [README.md](README.md#требования).
