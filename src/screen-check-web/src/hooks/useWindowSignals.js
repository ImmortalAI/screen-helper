import { useEffect, useRef, useState } from 'react'

/**
 * Подписывается на события переключения внимания:
 *  - document visibilitychange (вкладка ушла в фон / вернулась)
 *  - window blur   (окно/вкладка потеряли фокус)
 *  - window focus  (окно/вкладка получили фокус)
 *
 * Возвращает текущее состояние и журнал последних событий.
 */
export function useWindowSignals({ maxLog = 30 } = {}) {
  const [visibility, setVisibility] = useState(
    typeof document !== 'undefined' ? document.visibilityState : 'visible',
  )
  const [focused, setFocused] = useState(
    typeof document !== 'undefined' ? document.hasFocus() : true,
  )
  const [log, setLog] = useState([])
  const idRef = useRef(0)

  useEffect(() => {
    const push = (type, detail) => {
      const entry = {
        id: ++idRef.current,
        type,
        detail,
        at: new Date(),
      }
      setLog((prev) => [entry, ...prev].slice(0, maxLog))
    }

    const onVisibility = () => {
      setVisibility(document.visibilityState)
      push('visibilitychange', document.visibilityState)
    }
    const onBlur = () => {
      setFocused(false)
      push('blur', 'окно потеряло фокус')
    }
    const onFocus = () => {
      setFocused(true)
      push('focus', 'окно получило фокус')
    }

    document.addEventListener('visibilitychange', onVisibility)
    window.addEventListener('blur', onBlur)
    window.addEventListener('focus', onFocus)

    return () => {
      document.removeEventListener('visibilitychange', onVisibility)
      window.removeEventListener('blur', onBlur)
      window.removeEventListener('focus', onFocus)
    }
  }, [maxLog])

  const clear = () => setLog([])

  return { visibility, focused, log, clear }
}
