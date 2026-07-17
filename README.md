# Screen Helper

Ассистент по скриншотам: по горячей клавише приложение делает снимок **всего экрана**,
сразу отправляет его в установленный **Claude CLI** и показывает ответ во всплывающей
карточке поверх всех окон.

Ключевая особенность: **все элементы интерфейса невидимы на записи экрана и на
скриншотах** (демонстрация экрана в Zoom/Teams/OBS/Win+G, `PrintScreen`). Для
пользователя они видны, для любого захвата — нет.

> Платформа: Windows 10 версии **2004 (build 19041)** или новее / Windows 11.
> Стек: C# / .NET 8 / WPF.

---

## Как это работает

1. **Глобальный хоткей** (`Ctrl+Shift+Space` по умолчанию) регистрируется через
   `RegisterHotKey`. Приложение живёт в системном трее без главного окна.
2. По нажатию делается **чистый снимок всего рабочего стола** (все мониторы) и
   сохраняется в PNG во временную папку.
3. Запускается `claude -p` (промпт передаётся через stdin, картинка читается
   инструментом Read по имени файла), показывается карточка со спиннером.
4. Ответ выводится в той же карточке с **рендером Markdown и LaTeX** (списки, таблицы,
   код, формулы). Кнопка **Копировать** кладёт в буфер исходный Markdown, карточку можно
   таскать за заголовок. **Кнопки закрытия нет:** карточка сама исчезает через заданное
   время (`AutoHideSeconds`, по умолчанию 5 секунд), если на неё не наведена мышь
   (наведение ставит таймер на паузу). `Esc` — закрыть сразу.

### Markdown и формулы

Ответ рендерится в WPF `FlowDocument`: заголовки, списки, таблицы, цитаты, блоки кода,
ссылки, `**жирный**`/`*курсив*`/`~~зачёркнутый~~`, а математика — через LaTeX:
`$...$` внутри строки и `$$...$$` отдельным блоком (формы `\(...\)` / `\[...\]` тоже
понимаются). Формулы рисует [WpfMath](https://github.com/ForNeVeR/xaml-math), Markdown
парсит [Markdig](https://github.com/xoofx/markdig).

Обе библиотеки — **чистый WPF, без встроенного браузера**. Это принципиально: WebView2
создаёт дочерний HWND, который (а) не может рендериться в окне с `AllowsTransparency`
и (б) рисует в отдельном процессе, из-за чего гарантия невидимости на записи перестаёт
быть гарантией. Если LaTeX не распарсился — показывается исходный текст формулы, ответ
не теряется.

### Почему это не видно на записи

Каждый оверлей помечается флагом
[`SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)
(Windows 10 2004+). Окно рендерится на экране, но исключается из всех механизмов
захвата — Desktop Duplication, Windows Graphics Capture и GDI `BitBlt`. На старых
сборках есть запасной вариант `WDA_MONITOR`. Дополнительно окна получают стиль
`WS_EX_TOOLWINDOW`, чтобы не появляться в Alt+Tab и на панели задач.

Снимок при этом «чистый»: предыдущая карточка ответа закрывается **до** захвата,
поэтому интерфейс приложения не попадает в скриншот, уходящий в Claude.

---

## Требования

- **Windows 10 2004+ / Windows 11**
- **.NET 8 SDK** — <https://dotnet.microsoft.com/download/dotnet/8.0>
- **Claude CLI**, доступный в `PATH` как `claude`

### Установка Claude CLI

```powershell
# Вариант 1 — npm (нужен Node.js 18+)
npm install -g @anthropic-ai/claude-code

# Вариант 2 — официальный установщик
irm https://claude.ai/install.ps1 | iex
```

Проверка:

```powershell
claude --version
claude -p "скажи одно слово: готово"
```

При первом запуске Claude CLI попросит авторизоваться (`claude` в интерактивном
режиме) — сделайте это один раз.

---

## Сборка и запуск

```powershell
# из корня репозитория
dotnet build src/ScreenHelper/ScreenHelper.csproj -c Release

# запуск
dotnet run --project src/ScreenHelper/ScreenHelper.csproj -c Release
```

### Одиночный .exe

```powershell
dotnet publish src/ScreenHelper/ScreenHelper.csproj -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=true -o publish

# запустится значок в трее; горячая клавиша уже активна
.\publish\ScreenHelper.exe
```

> Приложение не показывает окон при старте — ищите иконку в системном трее.
> Двойной клик по иконке или пункт «Сделать скриншот» в контекстном меню запускают
> тот же сценарий, что и хоткей.

---

## Сборка через CI (GitHub Actions)

Workflow [`.github/workflows/build-windows.yml`](.github/workflows/build-windows.yml)
собирает Windows-версию на раннере `windows-latest` (.NET 8 SDK).

Триггеры:

- **push в `main` и любой pull request** — проверочная сборка. Готовый
  `ScreenHelper.exe` доступен как artifact на странице запуска во вкладке **Actions**.
- **push тега `v*`** (например `v1.0.0`) — сборка + автоматический **GitHub Release**
  с прикреплённым exe и авто-сгенерированными release notes.
- **Ручной запуск** — кнопка *Run workflow* во вкладке Actions (`workflow_dispatch`).

Публикуется **автономный одиночный .exe** (`--self-contained true`,
`PublishSingleFile=true`): включает рантайм .NET, поэтому у пользователя ничего
устанавливать не нужно — достаточно скачать один файл.

### Выпуск релиза

```powershell
git tag v1.0.0
git push origin v1.0.0
```

Тег вида `v1.2.3` задаёт версию сборки (`1.2.3`); у проверочных сборок версия
`1.0.0-ci.<номер запуска>`. Готовый exe появится в разделе **Releases**.

---

## Настройка

Файл конфигурации создаётся при первом запуске:
`%APPDATA%\ScreenHelper\config.json` (пункт трея «Открыть config.json»).

```json
{
  "Hotkey": "Ctrl+Shift+Space",
  "ClaudeExecutable": "claude",
  "ClaudeExtraArgs": ["--allowed-tools", "Read"],
  "PromptTemplate": "На изображении {FILE} — скриншот всего экрана. ...",
  "TimeoutSeconds": 120,
  "AutoHideSeconds": 5
}
```

- **Hotkey** — модификаторы `Ctrl`, `Shift`, `Alt`, `Win` + клавиша
  (`Space`, `A`, `F1`, `1` …). Пример: `Alt+Shift+S`.
- **PromptTemplate** — `{FILE}` подставляется именем файла скриншота. Промпт уходит
  в Claude через stdin, поэтому кавычки и переносы строк безопасны. По умолчанию просит
  Markdown и математику в `$...$` / `$$...$$` — если правите промпт, эти указания стоит
  сохранить, иначе рендер формул будет срабатывать реже.
- **ClaudeExtraArgs** — `--allowed-tools Read` обязателен: без него Claude в режиме
  `-p` не сможет прочитать картинку.
- **AutoHideSeconds** — сколько секунд карточка с ответом остаётся на экране (отсчёт
  на паузе, пока на неё наведена мышь). `0` или меньше — не скрывать автоматически,
  закрывать только по `Esc`.

Изменения применяются после перезапуска приложения.

---

## Ограничения / заметки

- **WDA_EXCLUDEFROMCAPTURE** работает только на Windows 10 2004+. На более старых
  системах используется `WDA_MONITOR` (тоже скрывает от записи, но с чуть иным
  поведением у отдельных приложений захвата).
- Снимается **весь виртуальный рабочий стол** (все мониторы) в физических пикселях.
- Приложение технически создаёт окна, но это безрамочные topmost-оверлеи-HUD —
  без заголовков, без панели задач, без Alt+Tab и невидимые для захвата. Это
  требование самого механизма `SetWindowDisplayAffinity` (флаг ставится на HWND).
- Ответ Claude зависит от вашей аутентификации/лимитов в Claude CLI.

---

## Структура проекта

```
src/ScreenHelper/
  App.xaml(.cs)              — точка входа, трей-приложение
  AppController.cs           — оркестрация: трей, хоткей, весь сценарий
  Settings.cs                — config.json
  Native/
    NativeMethods.cs         — P/Invoke (WDA, RegisterHotKey, метрики экрана)
    WindowShield.cs          — исключение из захвата + скрытие из Alt+Tab
    HotKey.cs / HotKeyManager — парсинг и регистрация глобального хоткея
  Capture/ScreenCapture.cs   — снимок всего виртуального экрана + сохранение в PNG
  Claude/ClaudeClient.cs     — запуск claude -p, промпт через stdin
  Ui/
    ResultWindow             — карточка со спиннером и ответом (авто-исчезает, AutoHideSeconds)
    Rendering/               — Markdown -> FlowDocument, LaTeX -> Geometry
```
