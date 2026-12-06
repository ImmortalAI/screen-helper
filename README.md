# Screen Helper

Ассистент по скриншотам: по горячей клавише приложение делает снимок **всего экрана**,
сразу передаёт его в выбранный **Claude CLI**, **Codex CLI** или **Oh My Pi (OMP)**
и показывает ответ во всплывающей карточке поверх всех окон.

Ключевая особенность: **все элементы интерфейса невидимы на записи экрана и на
скриншотах** (демонстрация экрана в Zoom/Teams/OBS/Win+G, `PrintScreen`). Для
пользователя они видны, для любого захвата — нет.

> Платформа: Windows (см. [поддерживаемые версии](#требования)).
> Стек: C# / .NET 10 LTS / WPF.

---

## Как это работает

1. **Глобальный хоткей** (`Ctrl+Shift+Space` по умолчанию) регистрируется через
   `RegisterHotKey`. Приложение живёт в системном трее без главного окна.
2. По нажатию делается **чистый снимок всего рабочего стола** (все мониторы) и
   сохраняется в PNG во временную папку.
3. Запускается выбранный CLI. Промпт уходит через stdin, Claude открывает PNG
   инструментом Read, а Codex и OMP получают его как вложение. Пока CLI работает,
   в карточке крутится спиннер. После запроса временный PNG удаляется.
4. Ответ выводится в той же карточке. Кнопка **Копировать**, перетаскивание за
   заголовок. **Кнопки закрытия нет:** карточка сама исчезает через 5 секунд, если
   на неё не наведена мышь (наведение ставит таймер на паузу). `Esc` — закрыть сразу.

### Почему это не видно на записи

Каждый оверлей помечается флагом
[`SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)
(Windows 10 2004+). Окно рендерится на экране, но исключается из всех механизмов
захвата — Desktop Duplication, Windows Graphics Capture и GDI `BitBlt`. На старых
сборках есть запасной вариант `WDA_MONITOR`. Дополнительно окна получают стиль
`WS_EX_TOOLWINDOW`, чтобы не появляться в Alt+Tab и на панели задач.

Снимок при этом «чистый»: предыдущая карточка ответа закрывается **до** захвата,
поэтому интерфейс приложения не попадает в скриншот, передаваемый провайдеру.

---

## Требования

- **Windows 11** или **Windows 10 21H2 LTSC/Enterprise** в редакции из
  [списка поддерживаемых ОС для .NET 10](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows).
- **.NET 10 SDK** для сборки — <https://dotnet.microsoft.com/download/dotnet/10.0>.
- **.NET Desktop Runtime 10 x64** для запуска опубликованного `win-x64` `.exe`
  без SDK. Обычного .NET Runtime для WPF недостаточно.
- Установленный и авторизованный **Claude CLI**, **Codex CLI** или **OMP**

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

### Установка Codex CLI

```powershell
irm https://chatgpt.com/codex/install.ps1 | iex
codex --version
codex login
```

Вызов CLI проверен с Codex **0.174.0**. Screen Helper запускает нативный `codex.exe`
без оболочки. Если в `PATH` доступен только npm-шим `codex.cmd`, укажите путь
к `codex.exe` в `CodexExecutable`.

### Установка OMP

```powershell
irm https://omp.sh/install.ps1 | iex
omp --version
omp login
```

Вызов проверен с OMP **19.4.6**. Screen Helper запускает нативный `omp.exe`
без TUI, инструментов и сохранения сессии. Авторизация остаётся в OMP:
добавлять ключи в `config.json` Screen Helper не нужно.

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

## Настройка

Файл конфигурации создаётся при первом запуске:
`%APPDATA%\ScreenHelper\config.json` (пункт трея «Открыть config.json»).

```json
{
  "Hotkey": "Ctrl+Shift+Space",
  "Provider": "claude",
  "ClaudeExecutable": "claude",
  "ClaudeExtraArgs": ["--allowed-tools", "Read"],
  "CodexExecutable": "codex",
  "OmpExecutable": "omp",
  "OmpModel": null,
  "PromptTemplate": "На изображении {FILE} — скриншот всего экрана. ...",
  "TimeoutSeconds": 120
}
```

- **Hotkey** — модификаторы `Ctrl`, `Shift`, `Alt`, `Win` + клавиша
  (`Space`, `A`, `F1`, `1` …). Пример: `Alt+Shift+S`.
- **Provider** — `claude` (по умолчанию, в том числе в старых конфигах без этого
  поля), `codex` или `omp`. При ошибке выбранного CLI приложение не переключается на другой.
- **CodexExecutable** — имя нативной команды в `PATH` или полный путь к `codex.exe`.
- **OmpExecutable** — имя нативной команды в `PATH` или полный путь к `omp.exe`.
- **OmpModel** — модель OMP в формате `provider/id`. Если не задана,
  Screen Helper использует модель, которую OMP выбрал для нового сеанса.
  Если роль `modelRoles.default` задана, но недоступна, снимок не уйдёт
  в модель другого провайдера. Снимок также не отправляется, если модель или её
  маршрут не принимает изображения, передача изображений запрещена в OMP или PNG больше 25 МиБ.
- **PromptTemplate** — `{FILE}` подставляется именем файла скриншота. Промпт уходит
  в выбранный CLI через stdin, поэтому кавычки и переносы строк безопасны.
- **ClaudeExtraArgs** — `--allowed-tools Read` обязателен: без него Claude в режиме
  `-p` не сможет прочитать картинку.

Изменения применяются после перезапуска приложения.
Некорректный конфиг или неизвестное значение `Provider` вызывают ошибку при запуске.

Например, для OMP выберите модель с поддержкой изображений из `omp models`:

```json
{
  "Provider": "omp",
  "OmpModel": "openai-codex/gpt-6.2-sol"
}
```

Изменения выбора модели в OMP учитываются при следующем снимке.

### Проверка провайдеров на Windows

1. Со старым `config.json` без `Provider` сделайте снимок: карточка должна
   показать ответ Claude с существующими настройками.
2. Укажите `"Provider": "codex"` и перезапустите приложение. Для проверки пути
   задайте `TMP` существующим каталогом с пробелами и кириллицей перед запуском
   из PowerShell. Сделайте снимок с текстом, которого нет в промпте: карточка
   Codex должна вернуть текст со снимка, а временный PNG — удалиться.
3. Укажите `"Provider": "omp"` и доступную модель с поддержкой изображений.
   Повторите захват с тем же `TMP`: карточка OMP должна вернуть текст со снимка.
   В профиле OMP без входа и без ключей в окружении вместо ответа должна
   появиться подсказка об авторизации.

---

## Ограничения / заметки

- **WDA_EXCLUDEFROMCAPTURE** доступен с Windows 10 версии 2004 (build 19041);
  `WDA_MONITOR` — запасной вариант. Это минимум для флага, а не для поддержки
  ОС в .NET 10.
- Снимается **весь виртуальный рабочий стол** (все мониторы) в физических пикселях.
- Приложение технически создаёт окна, но это безрамочные topmost-оверлеи-HUD —
  без заголовков, без панели задач, без Alt+Tab и невидимые для захвата. Это
  требование самого механизма `SetWindowDisplayAffinity` (флаг ставится на HWND).
- Ответ зависит от авторизации и лимитов выбранного CLI.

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
  Providers/                 — выбор Claude/Codex/OMP и общий запуск CLI
  Ui/
    ResultWindow             — карточка со спиннером и ответом (авто-исчезает через 5 с)
```
