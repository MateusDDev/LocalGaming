import { useEffect, useRef, useState } from 'react'
import { isGamepadApiAvailable } from './gamepadSender'

const SOUTH_BUTTON = 0 // A on Xbox layout, ✕ on PlayStation

/**
 * While the lobby is open: shows which controller is present and lets "A" start the connection,
 * so a session can begin from the couch without touching the screen.
 */
export function useLobbyGamepad(enabled: boolean, onConfirm: () => void): string | null {
  const [name, setName] = useState<string | null>(null)
  const confirmRef = useRef(onConfirm)
  confirmRef.current = onConfirm

  useEffect(() => {
    if (!enabled || !isGamepadApiAvailable()) return
    let frame = 0
    let wasPressed = true // ignore a button already held when the lobby opens
    const loop = () => {
      const pad = navigator.getGamepads().find((g) => g?.connected) ?? null
      setName(pad ? pad.id.replace(/\s*\(.*\)\s*$/, '') || pad.id : null)
      const pressed = pad?.buttons[SOUTH_BUTTON]?.pressed ?? false
      if (pressed && !wasPressed) confirmRef.current()
      wasPressed = pressed
      frame = requestAnimationFrame(loop)
    }
    frame = requestAnimationFrame(loop)
    return () => cancelAnimationFrame(frame)
  }, [enabled])

  return enabled ? name : null
}
