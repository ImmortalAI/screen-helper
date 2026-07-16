# Screen Helper

Гид по кодовой базе для правок. Приложение: по глобальному хоткею делает снимок
области экрана, шлёт его в установленный `claude` CLI и показывает ответ в оверлее,
**невидимом на записи экрана**.

Стек: **C# / .NET 8 / WPF** (+ WinForms только ради `NotifyIcon`). Платформа:
**Windows 10 2004+ / Windows 11** (нужен `WDA_EXCLUDEFROMCAPTURE`). Собирается и
запускается только под Windows — на macOS/Linux не компилируется (WPF Windows-only).

---

## Три требования, вокруг которых построено всё

1. **Невидимость на записи.** Каждый оверлей помечается
   `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)` — виден пользователю, но
   исключён из захвата (OBS/Teams/Zoom/Win+G/PrintScreen).
2. **Скриншот без нашего UI.** Снимок делается **до** показа любого оверлея; область
   вырезается из этого готового кадра, а не из живого экрана. Наш интерфейс физически
   не может попасть в картинку, уходящую в Claude.
3. **«Не создавать окон».** Формально окна есть (иначе флаг на HWND не поставить), но
   это безрамочные topmost-HUD: без заголовка, без панели задач, без Alt+Tab.

---

## Карта файлов

```
src/ScreenHelper/
  App.xaml(.cs)            Точка входа. ShutdownMode=OnExplicitShutdown (живёт в трее).
  AppController.cs         ★ Оркестратор: трей, хоткей, весь сценарий. Начинать чтение отсюда.
  Settings.cs              config.json в %APPDATA%\ScreenHelper. Дефолты на всё.
  app.manifest             PerMonitorV2 DPI + asInvoker + supportedOS Win10/11.

  Native/
    NativeMethods.cs       Голые P/Invoke + константы (WDA, MOD_*, SM_*VIRTUALSCREEN, WS_EX_*).
    WindowShield.cs        Apply(window): исключение из захвата + WS_EX_TOOLWINDOW.
    HotKey.cs              struct: парсинг "Ctrl+Shift+Space" -> (модификаторы, VK, Display).
    HotKeyManager.cs       Регистрация хоткея через невидимый HwndSource, событие Pressed.

  Capture/
    ScreenCapture.cs       Снимок всего виртуального экрана (GDI), вырез региона в PNG,
                           конвертация Bitmap -> BitmapSource для показа.

  Claude/
    ClaudeClient.cs        Запуск `claude -p`, промпт через stdin, чтение stdout, таймаут.

  Ui/
    RegionSelectWindow     Полноэкранный оверлей выбора области (замороженный кадр + рамка).
    ResultWindow           Карточка: спиннер загрузки -> текст ответа/ошибки.
```

★ = главный файл. Почти любая правка логики начинается с `AppController.cs`.

---

## Алгоритм (полный поток по нажатию хоткея)

Точка входа сценария — `AppController.RunCaptureFlow()` (`async void`, всегда на UI-потоке
через `Dispatcher.Invoke`). Триггеры: хоткей, двойной клик по трею, пункт меню «Сделать
скриншот» — все зовут один и тот же метод.

1. **Гард `_selecting`.** Если выбор области уже идёт — выходим (защита от повторного входа).
   Флаг сбрасывается сразу после закрытия оверлея выбора, поэтому во время запроса к Claude
   можно начать новый скриншот.
2. **`CloseResultWindow()`** — закрываем предыдущую карточку ответа, чтобы она не попала в
   новый замороженный кадр (её HWND исключён из захвата, но перестраховываемся).
3. **`ScreenCapture.CaptureVirtualScreen()`** — `Graphics.CopyFromScreen` по метрикам
   `SM_*VIRTUALSCREEN` (физические пиксели, т.к. процесс DPI-aware). Возвращает `Bitmap full`.
4. **`ScreenCapture.ToBitmapSource(full)`** — копия пикселей в замороженный `BitmapSource`
   (независим от `full`, `Freeze()`).
5. **`RegionSelectWindow.ShowDialog()`** (модально). Пользователь тянет рамку. Вернёт
   `SelectedPixelRegion` (в пикселях кадра) или null при `Esc`/right-click/микро-выделении.
6. **Вырез:** `ScreenCapture.CropToPng(full, region, filePath)` в
   `%TEMP%\ScreenHelper\shot_<timestamp>.png`. Рабочая папка = этот каталог.
7. **`ShowLoadingWindow()`** — новая `ResultWindow` со спиннером, сохраняется в `_resultWindow`.
8. **`QueryClaudeAsync(window, ...)`** → `ClaudeClient.AskAsync(prompt, workDir)`:
   промпт (`PromptTemplate` с подстановкой `{FILE}`) уходит в stdin, ответ читается из stdout.
9. **Показ результата:** если `window.IsLoaded` (пользователь не закрыл карточку) —
   `window.ShowResult(...)` либо `window.ShowError(...)`. PNG удаляется в `finally`.

`full` живёт до конца (dispose в `finally`) — используется только на шаге 6, дальше не нужен,
но освобождается после await (упрощение; можно освобождать раньше при оптимизации памяти).

---

## Ключевые инварианты и «почему так» (не сломать при правках)

- **Порядок «снимок → показ оверлея» нельзя менять.** Если показать оверлей до
  `CaptureVirtualScreen()`, он попадёт в кадр. Вырез всегда из `full`, не из живого экрана.

- **`WindowShield.Apply(this)` вызывается в `SourceInitialized`**, не раньше — до этого
  момента HWND ещё не существует и `SetWindowDisplayAffinity` не на что ставить. Это верно
  и для `RegionSelectWindow`, и для `ResultWindow`. Любое новое видимое окно ДОЛЖНО вызывать
  `WindowShield.Apply`, иначе оно будет видно на записи.

- **Маппинг DIP → пиксели** в `RegionSelectWindow.DipToPixels`: окно растянуто на
  виртуальный экран в DIP, замороженная картинка (`Stretch=Fill`) заполняет его целиком,
  поэтому масштаб = `frozen.PixelWidth / Root.ActualWidth`. Это делает вырез пиксельно точным
  независимо от DPI. Регион отсчитывается от левого-верхнего угла кадра (= начало
  виртуального экрана). Не заменять на `e.GetPosition` в абсолютных координатах без пересчёта.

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

---

## Где что менять (частые задачи)

| Задача | Файл(ы) |
|---|---|
| Дефолтный хоткей / промпт / аргументы CLI / таймаут | `Settings.cs` |
| Формат/логика вызова claude (флаги, стриминг, output-format) | `Claude/ClaudeClient.cs` |
| Внешний вид карточки ответа, копирование, позиция | `Ui/ResultWindow.xaml(.cs)` |
| Вид/поведение выделения области, подсказка, бейдж размера | `Ui/RegionSelectWindow.xaml(.cs)` |
| Пункты меню трея, иконка, балуны | `AppController.cs` (SetupTray, CreateTrayIcon) |
| Новые P/Invoke / константы | `Native/NativeMethods.cs` |
| Логика захвата/DPI/мультимонитор | `Capture/ScreenCapture.cs`, `RegionSelectWindow.DipToPixels` |
| Порядок шагов всего сценария | `AppController.RunCaptureFlow` / `QueryClaudeAsync` |

**Добавляете новое видимое окно?** Обязательно: `WindowStyle=None`, `ShowInTaskbar=False`,
`Topmost=True`, и `SourceInitialized += (_,_) => WindowShield.Apply(this)`. Иначе оно
засветится на записи и в Alt+Tab.

---

## Ограничения (известные, задокументированы в README)

- `WDA_EXCLUDEFROMCAPTURE` — только Win10 2004+; иначе fallback `WDA_MONITOR`.
- Смешанный DPI на нескольких мониторах: вырез точен (из физического кадра), но визуальная
  рамка может слегка расходиться с реальными границами рабочего стола.
- `ResultWindow` позиционируется по `SystemParameters.WorkArea` (рабочая область основного
  монитора, DIP) — правый нижний угол.

---

## Сборка / запуск

```powershell
dotnet run --project src/ScreenHelper/ScreenHelper.csproj -c Release          # запуск (иконка в трее)
dotnet publish src/ScreenHelper/ScreenHelper.csproj -c Release -r win-x64 `    # одиночный .exe
  --self-contained false -p:PublishSingleFile=true -o publish
```

Проверка окружения:  `claude --version` , затем `claude -p "скажи: готово"` .
Первый раз — авторизоваться через интерактивный `claude`.
