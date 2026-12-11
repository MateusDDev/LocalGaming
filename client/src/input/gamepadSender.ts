import type { ClientMessage, GamepadMessage } from '../protocol/messages'

// Reads the controllers connected to this device (Gamepad API) and streams their state to the server.
//
// The Gamepad API has no "button pressed" events: you poll navigator.getGamepads() every frame.
// It only exists on secure pages (HTTPS or localhost), and a controller only shows up after the
// user presses one of its buttons while the page is open (a browser privacy rule).

const MAX_CONTROLLERS = 4
const STANDARD_BUTTONS = 17
const LEFT_TRIGGER = 6
const RIGHT_TRIGGER = 7
const HEARTBEAT_MS = 100

export type ConnectedController = { slot: number; name: string; standard: boolean }

export function isGamepadApiAvailable(): boolean {
  return window.isSecureContext && typeof navigator.getGamepads === 'function'
}

export class GamepadSender {
  /** Browser gamepad index → our slot 0-3 (browser indexes can have gaps or go above 3). */
  private readonly slots = new Map<number, number>()
  private readonly lastSent = new Map<number, { key: string; at: number }>()
  private frame = 0
  private readonly send: (message: ClientMessage) => void
  private readonly onControllersChanged: (controllers: ConnectedController[]) => void
  private lastControllersKey = ''

  constructor(send: (message: ClientMessage) => void, onControllersChanged: (controllers: ConnectedController[]) => void) {
    this.send = send
    this.onControllersChanged = onControllersChanged
  }

  start() {
    if (!isGamepadApiAvailable()) return
    window.addEventListener('gamepaddisconnected', this.onDisconnected)
    const loop = () => {
      this.poll()
      this.frame = requestAnimationFrame(loop)
    }
    this.frame = requestAnimationFrame(loop)
  }

  stop() {
    cancelAnimationFrame(this.frame)
    window.removeEventListener('gamepaddisconnected', this.onDisconnected)
    for (const slot of this.slots.values()) this.send({ type: 'gamepadDisconnected', index: slot })
    this.slots.clear()
    this.lastSent.clear()
  }

  private poll() {
    const now = performance.now()
    const controllers: ConnectedController[] = []

    for (const gamepad of navigator.getGamepads()) {
      if (!gamepad?.connected) continue
      const slot = this.slotFor(gamepad.index)
      if (slot === undefined) continue
      controllers.push({ slot, name: gamepad.id, standard: gamepad.mapping === 'standard' })

      const message = toMessage(slot, gamepad)
      const key = JSON.stringify(message)
      const last = this.lastSent.get(slot)
      // Send on change, and as a heartbeat so the server knows we are still here.
      if (!last || last.key !== key || now - last.at >= HEARTBEAT_MS) {
        this.send({ ...message, sentAt: Math.round(now) })
        this.lastSent.set(slot, { key, at: now })
      }
    }

    const controllersKey = controllers.map((c) => `${c.slot}:${c.name}`).join('|')
    if (controllersKey !== this.lastControllersKey) {
      this.lastControllersKey = controllersKey
      this.onControllersChanged(controllers)
    }
  }

  private slotFor(browserIndex: number): number | undefined {
    const existing = this.slots.get(browserIndex)
    if (existing !== undefined) return existing
    const used = new Set(this.slots.values())
    for (let slot = 0; slot < MAX_CONTROLLERS; slot++) {
      if (!used.has(slot)) {
        this.slots.set(browserIndex, slot)
        return slot
      }
    }
    return undefined
  }

  private readonly onDisconnected = (event: GamepadEvent) => {
    const slot = this.slots.get(event.gamepad.index)
    if (slot === undefined) return
    this.slots.delete(event.gamepad.index)
    this.lastSent.delete(slot)
    this.send({ type: 'gamepadDisconnected', index: slot })
  }
}

function toMessage(slot: number, gamepad: Gamepad): GamepadMessage {
  let buttons = 0
  for (let i = 0; i < Math.min(gamepad.buttons.length, STANDARD_BUTTONS); i++) {
    if (gamepad.buttons[i].pressed) buttons |= 1 << i
  }

  return {
    type: 'gamepad',
    index: slot,
    buttons: buttons >>> 0,
    leftTrigger: round(gamepad.buttons[LEFT_TRIGGER]?.value ?? 0),
    rightTrigger: round(gamepad.buttons[RIGHT_TRIGGER]?.value ?? 0),
    leftX: round(gamepad.axes[0] ?? 0),
    leftY: round(gamepad.axes[1] ?? 0),
    rightX: round(gamepad.axes[2] ?? 0),
    rightY: round(gamepad.axes[3] ?? 0),
  }
}

/** 3 decimals is finer than any stick reports, and keeps tiny sensor noise from counting as a change. */
function round(value: number): number {
  return Math.round(value * 1000) / 1000
}
