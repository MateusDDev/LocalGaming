// Control-channel messages. Mirror of server/src/LocalGaming.Core/Protocol/ControlMessages.cs:
// keep both in sync. The "type" field is the discriminator on both sides.

export type PingMessage = { type: 'ping'; sequence: number; clientTime: number }
export type PongMessage = { type: 'pong'; sequence: number; clientTime: number }

/**
 * Full state of one controller. Buttons use the W3C "standard gamepad" layout: bit i = buttons[i].
 * Triggers 0..1; sticks -1..1 with Y positive = down (as the browser reports them).
 * Sent on every change and at least every ~100 ms: the server releases everything after ~500 ms of silence.
 */
export type GamepadMessage = {
  type: 'gamepad'
  index: number
  buttons: number
  leftTrigger: number
  rightTrigger: number
  leftX: number
  leftY: number
  rightX: number
  rightY: number
  /** performance.now() when sent: lets the server tell network delays from browser stalls. */
  sentAt?: number
}

export type GamepadDisconnectedMessage = { type: 'gamepadDisconnected'; index: number }

export type ClientMessage = PingMessage | GamepadMessage | GamepadDisconnectedMessage
export type ServerMessage = PongMessage

export function parseServerMessage(data: string): ServerMessage | null {
  try {
    const message = JSON.parse(data) as { type?: unknown }
    return message.type === 'pong' ? (message as PongMessage) : null
  } catch {
    return null
  }
}
