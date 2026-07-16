import { useCallback, useEffect, useRef, useState } from 'react'

/**
 * Захватывает демонстрацию экрана через getDisplayMedia, проверяет, что
 * пользователь выбрал ВЕСЬ экран (displaySurface === 'monitor'), и рисует
 * картинку на canvas с задержкой в delayMs миллисекунд.
 *
 * Задержка реализована кольцевым буфером кадров: каждый кадр захватывается
 * в ImageBitmap с меткой времени, а на экран выводится кадр, которому уже
 * исполнилось >= delayMs. Первые delayMs секунд canvas остаётся заглушкой —
 * это и есть видимая демонстрация «отставания на 5 секунд».
 */
export function useDelayedScreenShare({ delayMs = 5000, captureFps = 15 } = {}) {
  const [status, setStatus] = useState('idle') // idle | requesting | active | error
  const [error, setError] = useState(null)
  const [surface, setSurface] = useState(null) // monitor | window | browser | null
  const [buffering, setBuffering] = useState(false)

  const videoRef = useRef(null) // скрытое <video> с живым потоком
  const canvasRef = useRef(null) // видимый <canvas> с отложенной картинкой

  const streamRef = useRef(null)
  const bufferRef = useRef([]) // [{ t, bitmap }]
  const captureTimerRef = useRef(0)
  const rafRef = useRef(0)
  const startedAtRef = useRef(0)

  const cleanup = useCallback(() => {
    clearInterval(captureTimerRef.current)
    cancelAnimationFrame(rafRef.current)
    captureTimerRef.current = 0
    rafRef.current = 0

    for (const frame of bufferRef.current) frame.bitmap.close?.()
    bufferRef.current = []

    if (streamRef.current) {
      for (const track of streamRef.current.getTracks()) track.stop()
      streamRef.current = null
    }
    if (videoRef.current) videoRef.current.srcObject = null

    const canvas = canvasRef.current
    if (canvas) {
      const ctx = canvas.getContext('2d')
      ctx?.clearRect(0, 0, canvas.width, canvas.height)
    }
  }, [])

  const stop = useCallback(() => {
    cleanup()
    setStatus('idle')
    setSurface(null)
    setBuffering(false)
  }, [cleanup])

  const startLoops = useCallback(() => {
    const video = videoRef.current
    const canvas = canvasRef.current
    if (!video || !canvas) return
    const ctx = canvas.getContext('2d')
    startedAtRef.current = performance.now()

    // Захват кадров в буфер с частотой captureFps.
    const intervalMs = Math.round(1000 / captureFps)
    captureTimerRef.current = setInterval(() => {
      if (video.readyState < 2 || video.videoWidth === 0) return
      const t = performance.now()
      createImageBitmap(video).then(
        (bitmap) => {
          if (!streamRef.current) {
            bitmap.close?.()
            return
          }
          bufferRef.current.push({ t, bitmap })
        },
        () => {}, // кадр мог не декодироваться — пропускаем
      )
    }, intervalMs)

    // Рендер отложенного кадра.
    const render = () => {
      rafRef.current = requestAnimationFrame(render)
      const buf = bufferRef.current
      const target = performance.now() - delayMs

      // Выкидываем кадры старше следующего подходящего.
      while (buf.length > 1 && buf[1].t <= target) {
        buf.shift().bitmap.close?.()
      }

      const isBuffering = performance.now() - startedAtRef.current < delayMs
      setBuffering(isBuffering)

      if (buf.length && buf[0].t <= target) {
        const frame = buf[0]
        if (canvas.width !== frame.bitmap.width) canvas.width = frame.bitmap.width
        if (canvas.height !== frame.bitmap.height) canvas.height = frame.bitmap.height
        ctx.drawImage(frame.bitmap, 0, 0)
      }
    }
    rafRef.current = requestAnimationFrame(render)
  }, [captureFps, delayMs])

  const start = useCallback(async () => {
    if (status === 'requesting' || status === 'active') return
    setError(null)
    setStatus('requesting')

    if (!navigator.mediaDevices?.getDisplayMedia) {
      setError('Браузер не поддерживает getDisplayMedia (нужен secure context: https или localhost).')
      setStatus('error')
      return
    }

    let stream
    try {
      stream = await navigator.mediaDevices.getDisplayMedia({
        // Подсказка браузеру предпочесть выбор целого монитора.
        video: { displaySurface: 'monitor', frameRate: captureFps },
        audio: false,
      })
    } catch (err) {
      // Пользователь нажал «Отмена» или запрет прав.
      setError(err?.name === 'NotAllowedError' ? 'Демонстрация отменена или запрещена.' : String(err?.message || err))
      setStatus('error')
      return
    }

    const track = stream.getVideoTracks()[0]
    const settings = track.getSettings?.() || {}
    const kind = settings.displaySurface ?? null
    setSurface(kind)

    // ★ Главная проверка: должен быть выбран ВЕСЬ экран (монитор), не окно/вкладка.
    if (kind && kind !== 'monitor') {
      for (const t of stream.getTracks()) t.stop()
      setError(
        kind === 'window'
          ? 'Выбрано отдельное окно. Нужно демонстрировать ВЕСЬ экран — перезапустите и выберите «Весь экран».'
          : kind === 'browser'
            ? 'Выбрана вкладка браузера. Нужно демонстрировать ВЕСЬ экран.'
            : `Выбран источник «${kind}». Нужен весь экран.`,
      )
      setStatus('error')
      return
    }
    if (!kind) {
      // Некоторые браузеры (например, Firefox) не отдают displaySurface —
      // проверить программно нельзя, продолжаем, но предупреждаем в UI через surface=null.
    }

    streamRef.current = stream

    // Если пользователь остановит показ через плашку браузера — корректно свернуться.
    track.addEventListener('ended', () => stop())

    const video = videoRef.current
    video.srcObject = stream
    video.muted = true
    await video.play().catch(() => {})

    setStatus('active')
    startLoops()
  }, [status, captureFps, startLoops, stop])

  useEffect(() => cleanup, [cleanup])

  return {
    status,
    error,
    surface,
    buffering,
    delayMs,
    videoRef,
    canvasRef,
    start,
    stop,
  }
}
