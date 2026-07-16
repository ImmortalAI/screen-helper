import { useDelayedScreenShare } from './hooks/useDelayedScreenShare.js'
import { useWindowSignals } from './hooks/useWindowSignals.js'

const DELAY_MS = 5000

function fmtTime(date) {
  return date.toLocaleTimeString('ru-RU', { hour12: false }) + '.' + String(date.getMilliseconds()).padStart(3, '0')
}

function surfaceLabel(surface) {
  switch (surface) {
    case 'monitor':
      return 'Весь экран ✓'
    case 'window':
      return 'Отдельное окно ✗'
    case 'browser':
      return 'Вкладка браузера ✗'
    case null:
    case undefined:
      return 'Источник неизвестен (браузер не сообщил)'
    default:
      return String(surface)
  }
}

export default function App() {
  const share = useDelayedScreenShare({ delayMs: DELAY_MS, captureFps: 15 })
  const signals = useWindowSignals()

  const isMonitor = share.surface === 'monitor'
  const isActive = share.status === 'active'

  return (
    <div className="app">
      <header className="app__head">
        <h1>Screen Check</h1>
        <p className="muted">
          Проверка демонстрации экрана для ScreenHelper: весь экран + отложенный превью + сигналы окна.
        </p>
      </header>

      <div className="grid">
        {/* ─────────── Блок 1: демонстрация всего экрана с задержкой ─────────── */}
        <section className="card">
          <div className="card__head">
            <h2>1. Демонстрация всего экрана</h2>
            <span className={`pill pill--${isActive ? (isMonitor ? 'ok' : 'warn') : 'idle'}`}>
              {isActive ? surfaceLabel(share.surface) : 'выключено'}
            </span>
          </div>

          <div className="controls">
            {!isActive ? (
              <button className="btn btn--primary" onClick={share.start} disabled={share.status === 'requesting'}>
                {share.status === 'requesting' ? 'Ожидание выбора…' : 'Включить демонстрацию'}
              </button>
            ) : (
              <button className="btn btn--danger" onClick={share.stop}>
                Остановить
              </button>
            )}
            <span className="muted">
              Превью показывается на этой же странице с задержкой {DELAY_MS / 1000} сек.
            </span>
          </div>

          {share.error && <div className="alert alert--error">{share.error}</div>}
          {isActive && !isMonitor && share.surface === null && (
            <div className="alert alert--warn">
              Браузер не сообщил тип источника — программно убедиться, что это весь экран, нельзя.
            </div>
          )}

          <div className="stage">
            <canvas ref={share.canvasRef} className="stage__canvas" />
            {isActive && share.buffering && (
              <div className="stage__overlay">
                Буфер задержки наполняется… первые {DELAY_MS / 1000} сек экран пуст
              </div>
            )}
            {!isActive && <div className="stage__overlay stage__overlay--idle">Демонстрация выключена</div>}
            {/* Живой поток — скрыт, служит источником кадров для буфера. */}
            <video ref={share.videoRef} className="hidden-video" playsInline muted />
          </div>
        </section>

        {/* ─────────── Блок 2: сигналы окна ─────────── */}
        <section className="card">
          <div className="card__head">
            <h2>2. Сигналы окна</h2>
          </div>

          <div className="states">
            <div className={`state state--${signals.visibility === 'visible' ? 'ok' : 'warn'}`}>
              <span className="state__label">visibilityState</span>
              <span className="state__value">{signals.visibility}</span>
            </div>
            <div className={`state state--${signals.focused ? 'ok' : 'warn'}`}>
              <span className="state__label">focus</span>
              <span className="state__value">{signals.focused ? 'в фокусе' : 'нет фокуса'}</span>
            </div>
          </div>

          <div className="log__head">
            <span className="muted">Журнал событий (visibilitychange / blur / focus)</span>
            <button className="btn btn--ghost" onClick={signals.clear} disabled={signals.log.length === 0}>
              Очистить
            </button>
          </div>

          <ul className="log">
            {signals.log.length === 0 && (
              <li className="log__empty muted">Переключитесь на другое окно/вкладку, чтобы увидеть события.</li>
            )}
            {signals.log.map((e) => (
              <li key={e.id} className={`log__item log__item--${e.type}`}>
                <span className="log__time">{fmtTime(e.at)}</span>
                <span className="log__type">{e.type}</span>
                <span className="log__detail muted">{e.detail}</span>
              </li>
            ))}
          </ul>
        </section>
      </div>
    </div>
  )
}
