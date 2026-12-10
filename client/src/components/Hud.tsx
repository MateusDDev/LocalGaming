import { useEffect, useState } from 'react'
import { ExitIcon, ExpandIcon, MutedIcon, ShrinkIcon, StatsIcon, VolumeIcon } from './Icons'

type Props = {
  visible: boolean
  showStats: boolean
  muted: boolean
  onToggleStats: () => void
  onToggleMute: () => void
  onExit: () => void
}

/** Top bar while playing. Fades out when idle (see useIdle) so nothing covers the game. */
export function Hud({ visible, showStats, muted, onToggleStats, onToggleMute, onExit }: Props) {
  const fullscreen = useFullscreen()

  return (
    <header className={`hud ${visible ? 'is-visible' : ''}`}>
      <span className="hud-title">LocalGaming</span>
      <nav className="hud-actions" aria-label="Controles da transmissão">
        <HudButton label="Estatísticas" shortcut="S" active={showStats} onClick={onToggleStats}>
          <StatsIcon />
        </HudButton>
        <HudButton label={muted ? 'Ativar som' : 'Silenciar'} shortcut="M" active={muted} onClick={onToggleMute}>
          {muted ? <MutedIcon /> : <VolumeIcon />}
        </HudButton>
        <HudButton label={fullscreen ? 'Sair da tela cheia' : 'Tela cheia'} shortcut="F" onClick={toggleFullscreen}>
          {fullscreen ? <ShrinkIcon /> : <ExpandIcon />}
        </HudButton>
        <HudButton label="Desconectar" onClick={onExit} danger>
          <ExitIcon />
        </HudButton>
      </nav>
    </header>
  )
}

type HudButtonProps = {
  label: string
  shortcut?: string
  active?: boolean
  danger?: boolean
  onClick: () => void
  children: React.ReactNode
}

function HudButton({ label, shortcut, active, danger, onClick, children }: HudButtonProps) {
  return (
    <button
      className={`hud-button ${active ? 'is-active' : ''} ${danger ? 'is-danger' : ''}`}
      onClick={onClick}
      title={shortcut ? `${label} (${shortcut})` : label}
      aria-pressed={active}
    >
      {children}
      <span className="hud-label">{label}</span>
    </button>
  )
}

export function toggleFullscreen() {
  if (document.fullscreenElement) {
    void document.exitFullscreen()
    return
  }
  void document.documentElement
    .requestFullscreen?.()
    // Phones are played sideways: keep the picture landscape even if the phone is tilted.
    // Only allowed in fullscreen, and not supported everywhere (e.g. iOS), so failures are ignored.
    .then(() => (screen.orientation as ScreenOrientation & { lock?: (o: string) => Promise<void> }).lock?.('landscape'))
    .catch(() => undefined)
}

function useFullscreen(): boolean {
  const [fullscreen, setFullscreen] = useState(() => document.fullscreenElement !== null)
  useEffect(() => {
    const onChange = () => setFullscreen(document.fullscreenElement !== null)
    document.addEventListener('fullscreenchange', onChange)
    return () => document.removeEventListener('fullscreenchange', onChange)
  }, [])
  return fullscreen
}

/** True while the user moved the mouse or touched the screen in the last `timeoutMs`. */
export function useIdle(timeoutMs: number): boolean {
  const [active, setActive] = useState(true)
  useEffect(() => {
    let timer = window.setTimeout(() => setActive(false), timeoutMs)
    const wake = () => {
      setActive(true)
      window.clearTimeout(timer)
      timer = window.setTimeout(() => setActive(false), timeoutMs)
    }
    const events = ['pointermove', 'pointerdown', 'keydown'] as const
    events.forEach((e) => window.addEventListener(e, wake))
    return () => {
      window.clearTimeout(timer)
      events.forEach((e) => window.removeEventListener(e, wake))
    }
  }, [timeoutMs])
  return !active
}
