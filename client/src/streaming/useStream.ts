import { useCallback, useEffect, useRef, useState } from 'react'
import { GamepadSender, type ConnectedController } from '../input/gamepadSender'
import { parseServerMessage, type ClientMessage } from '../protocol/messages'
import { StreamStatsSampler, type StreamStats } from './streamStats'
import { connectWhep, type StreamConnection } from './whepClient'

export type StreamStatus = 'idle' | 'connecting' | 'playing' | 'error'

const WHEP_ENDPOINT = '/api/whep'
const STATS_INTERVAL_MS = 1000

/** Owns the connection lifecycle: connect, measure, detect failure, disconnect. */
export function useStream() {
  const [status, setStatus] = useState<StreamStatus>('idle')
  const [error, setError] = useState<string | null>(null)
  const [stream, setStream] = useState<MediaStream | null>(null)
  const [stats, setStats] = useState<StreamStats | null>(null)
  const [controllers, setControllers] = useState<ConnectedController[]>([])
  const connectionRef = useRef<StreamConnection | null>(null)
  const gamepadsRef = useRef<GamepadSender | null>(null)

  const disconnect = useCallback(async () => {
    const connection = connectionRef.current
    connectionRef.current = null
    gamepadsRef.current?.stop()
    gamepadsRef.current = null
    setStream(null)
    setStats(null)
    setControllers([])
    await connection?.close()
  }, [])

  const connect = useCallback(async (accessKey: string) => {
    await disconnect()
    setStatus('connecting')
    setError(null)

    try {
      const connection = await connectWhep(WHEP_ENDPOINT, accessKey)
      connectionRef.current = connection
      setStream(connection.stream)

      connection.peer.addEventListener('connectionstatechange', () => {
        const state = connection.peer.connectionState
        if (connectionRef.current !== connection) return
        if (state === 'connected') setStatus('playing')
        if (state === 'failed' || state === 'disconnected' || state === 'closed') {
          setStatus('error')
          setError('Conexão perdida com o servidor.')
          void disconnect()
        }
      })

      startMeasuring(connection, setStats)

      // Controllers go over the same control channel, once it is open.
      const sendControl = (message: ClientMessage) => {
        if (connection.control.readyState === 'open') connection.control.send(JSON.stringify(message))
      }
      connection.control.addEventListener('open', () => {
        if (connectionRef.current !== connection) return
        const sender = new GamepadSender(sendControl, setControllers)
        gamepadsRef.current = sender
        sender.start()
      })
    } catch (e) {
      setStatus('error')
      setError(e instanceof Error ? e.message : String(e))
    }
  }, [disconnect])

  useEffect(() => {
    // Closing or reloading the tab: tell the server now, or the session (and its virtual
    // controllers) would linger until the connection times out.
    const onPageHide = () => void disconnect()
    window.addEventListener('pagehide', onPageHide)
    return () => {
      window.removeEventListener('pagehide', onPageHide)
      void disconnect()
    }
  }, [disconnect])

  return { status, error, stream, stats, controllers, connect, disconnect }
}

/** Pings over the control channel and samples getStats until the connection closes. */
function startMeasuring(connection: StreamConnection, onStats: (stats: StreamStats) => void) {
  const sampler = new StreamStatsSampler()
  let sequence = 0
  let rttMs: number | null = null

  connection.control.addEventListener('message', (event) => {
    const message = parseServerMessage(String(event.data))
    if (message?.type === 'pong') rttMs = performance.now() - message.clientTime
  })

  const timer = setInterval(async () => {
    if (connection.peer.connectionState === 'closed') {
      clearInterval(timer)
      return
    }

    if (connection.control.readyState === 'open') {
      const ping: ClientMessage = { type: 'ping', sequence: sequence++, clientTime: performance.now() }
      connection.control.send(JSON.stringify(ping))
    }

    const stats = await sampler.sample(connection.peer, rttMs)
    if (stats) onStats(stats)
  }, STATS_INTERVAL_MS)
}
