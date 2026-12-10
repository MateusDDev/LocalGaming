import { useEffect, useRef, useState } from 'react'
import { isGamepadApiAvailable, type ConnectedController } from '../input/gamepadSender'
import { AlertIcon, GamepadIcon } from './Icons'

type Props = { controllers: ConnectedController[]; hintVisible: boolean }

type Toast = { id: number; text: string; tone: 'in' | 'out' }

const TOAST_MS = 3500

/**
 * While playing: a short toast when a controller joins or leaves, and a hint while there is none.
 * Stays out of the way otherwise.
 */
export function ControllerStatus({ controllers, hintVisible }: Props) {
  const toasts = useControllerToasts(controllers)

  return (
    <div className="controller-area" aria-live="polite">
      {toasts.map((t) => (
        <p key={t.id} className={`toast toast-${t.tone}`}>
          <GamepadIcon size={18} />
          <span>{t.text}</span>
        </p>
      ))}

      {!isGamepadApiAvailable() ? (
        <p className="pill pill-warn">
          <AlertIcon size={16} />
          <span>Controle indisponível: abra a página em HTTPS</span>
        </p>
      ) : (
        controllers.length === 0 &&
        hintVisible && (
          <p className="pill">
            <GamepadIcon size={16} />
            <span>Aperte um botão do controle para usá-lo</span>
          </p>
        )
      )}
    </div>
  )
}

function useControllerToasts(controllers: ConnectedController[]): Toast[] {
  const [toasts, setToasts] = useState<Toast[]>([])
  const previous = useRef(new Map<number, string>())
  const nextId = useRef(0)

  useEffect(() => {
    const now = new Map(controllers.map((c) => [c.slot, shortName(c.name)]))
    const added: Toast[] = []
    for (const [slot, name] of now) {
      if (!previous.current.has(slot)) added.push({ id: nextId.current++, tone: 'in', text: `Jogador ${slot + 1} conectado · ${name}` })
    }
    for (const [slot, name] of previous.current) {
      if (!now.has(slot)) added.push({ id: nextId.current++, tone: 'out', text: `Jogador ${slot + 1} desconectado · ${name}` })
    }
    previous.current = now
    if (added.length === 0) return

    setToasts((list) => [...list, ...added])
    const ids = new Set(added.map((t) => t.id))
    const timer = window.setTimeout(() => setToasts((list) => list.filter((t) => !ids.has(t.id))), TOAST_MS)
    return () => window.clearTimeout(timer)
  }, [controllers])

  return toasts
}

/** "Xbox Wireless Controller (STANDARD GAMEPAD Vendor: 045e Product: 0b13)" → "Xbox Wireless Controller". */
function shortName(id: string): string {
  return id.replace(/\s*\(.*\)\s*$/, '') || id
}
