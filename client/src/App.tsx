import { useCallback, useEffect, useMemo, useState } from 'react'
import { ControllerStatus } from './components/ControllerStatus'
import { Hud, toggleFullscreen, useIdle } from './components/Hud'
import { Lobby } from './components/Lobby'
import { StatsOverlay } from './components/StatsOverlay'
import { StreamPlayer } from './components/StreamPlayer'
import { initialAccessKey, normalize, saveAccessKey } from './streaming/accessKey'
import { useStream } from './streaming/useStream'

const HUD_IDLE_MS = 3000

export default function App() {
  const { status, error, stream, stats, controllers, connect, disconnect } = useStream()
  const [showStats, setShowStats] = useStoredFlag('localgaming.showStats', false)
  const [muted, setMuted] = useState(false)
  const [accessKey, setAccessKey] = useState(initialAccessKey)
  const playing = status === 'playing'
  const idle = useIdle(HUD_IDLE_MS)

  const toggleStats = useCallback(() => setShowStats((s) => !s), [setShowStats])
  const toggleMute = useCallback(() => setMuted((m) => !m), [])
  const exit = useCallback(() => void disconnect().then(() => location.reload()), [disconnect])
  const shortcuts = useMemo(() => ({ s: toggleStats, m: toggleMute, f: toggleFullscreen }), [toggleStats, toggleMute])

  useShortcuts(playing, shortcuts)

  const connectWithKey = useCallback(() => {
    const key = normalize(accessKey)
    if (!key) return
    saveAccessKey(key)
    void connect(key)
  }, [accessKey, connect])

  return (
    <main className={`app ${playing && idle ? 'is-idle' : ''}`}>
      <StreamPlayer stream={stream} muted={muted} />

      {!playing && (
        <Lobby
          connecting={status === 'connecting'}
          error={error}
          accessKey={accessKey}
          onAccessKeyChange={setAccessKey}
          onConnect={connectWithKey}
        />
      )}

      {playing && (
        <>
          <Hud
            visible={!idle}
            showStats={showStats}
            muted={muted}
            onToggleStats={toggleStats}
            onToggleMute={toggleMute}
            onExit={exit}
          />
          {showStats && stats && <StatsOverlay stats={stats} />}
          <ControllerStatus controllers={controllers} hintVisible={!idle} />
        </>
      )}
    </main>
  )
}

/** A boolean preference remembered by this browser (e.g. stats always on for a test device). */
function useStoredFlag(key: string, initial: boolean) {
  const [value, setValue] = useState(() => {
    const stored = localStorage.getItem(key)
    return stored === null ? initial : stored === '1'
  })
  useEffect(() => localStorage.setItem(key, value ? '1' : '0'), [key, value])
  return [value, setValue] as const
}

/** Single-key shortcuts while playing (ignored with modifier keys or while typing). */
function useShortcuts(enabled: boolean, actions: Record<string, () => void>) {
  useEffect(() => {
    if (!enabled) return
    const onKey = (event: KeyboardEvent) => {
      if (event.ctrlKey || event.metaKey || event.altKey || event.repeat) return
      if (event.target instanceof HTMLInputElement || event.target instanceof HTMLTextAreaElement) return
      const action = actions[event.key.toLowerCase()]
      if (action) {
        event.preventDefault()
        action()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [enabled, actions])
}
