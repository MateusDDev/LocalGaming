// WHEP client: sends an SDP offer to the server and applies its answer (RFC 9725 shape).

import { AccessDeniedError } from './accessKey'

export type StreamConnection = {
  peer: RTCPeerConnection
  /** Control channel (ping today; gamepad input next). */
  control: RTCDataChannel
  stream: MediaStream
  close: () => Promise<void>
}

const ICE_GATHERING_TIMEOUT_MS = 1500

export async function connectWhep(endpoint: string, accessKey: string): Promise<StreamConnection> {
  // WHEP's auth scheme: a bearer token on every signaling request.
  const auth = { Authorization: `Bearer ${accessKey}` }

  // LAN only: host candidates are enough, no STUN/TURN.
  const peer = new RTCPeerConnection({ iceServers: [] })
  const stream = new MediaStream()

  peer.addTransceiver('video', { direction: 'recvonly' })
  peer.addTransceiver('audio', { direction: 'recvonly' })
  peer.ontrack = (event) => {
    stream.addTrack(event.track)
    requestMinimumLatency(event.receiver)
  }

  // Created before the offer so the SCTP association is negotiated now: more channels (e.g. an
  // unreliable one for analog stick state) can be opened later without new signaling.
  // Reliable and ordered: a lost "button released" would leave a button stuck.
  const control = peer.createDataChannel('control')

  try {
    await peer.setLocalDescription(await peer.createOffer())
    await waitForIceGathering(peer)

    const response = await fetch(endpoint, {
      method: 'POST',
      headers: { 'Content-Type': 'application/sdp', ...auth },
      body: peer.localDescription!.sdp,
    })
    if (response.status === 401) {
      throw new AccessDeniedError()
    }
    if (response.status !== 201) {
      throw new Error(`Servidor recusou a conexão (${response.status}): ${await response.text()}`)
    }

    const sessionUrl = response.headers.get('Location')
    await peer.setRemoteDescription({ type: 'answer', sdp: separateSyncGroups(await response.text()) })

    return {
      peer,
      control,
      stream,
      close: async () => {
        peer.close()
        if (sessionUrl) {
          // keepalive: the request still goes out when the page is closing or reloading.
          await fetch(sessionUrl, { method: 'DELETE', headers: auth, keepalive: true }).catch(() => undefined)
        }
      },
    }
  } catch (error) {
    peer.close()
    throw error
  }
}

/**
 * Puts video and audio in different "streams" (a=msid) so the browser does NOT lip-sync them.
 *
 * The server's answer has no a=msid lines, so the browser groups both tracks together and keeps
 * them in sync: video waits for the (bigger) audio buffer, and on Wi-Fi the audio keeps being
 * stretched and squeezed to follow the video, which sounds like a siren. For a game, low latency
 * on each matters more than perfect lip sync (both already leave the PC together).
 */
export function separateSyncGroups(sdp: string): string {
  const out: string[] = []
  let pending: string | null = null
  for (const line of sdp.split('\r\n')) {
    if (line.startsWith('m=')) {
      const kind = line.slice(2, line.indexOf(' '))
      pending = kind === 'video' || kind === 'audio' ? `a=msid:localgaming-${kind} ${kind}` : null
    } else if (pending && line.startsWith('a=')) {
      if (!line.startsWith('a=msid:')) out.push(pending)
      pending = null
    }
    out.push(line)
  }
  return out.join('\r\n')
}

/** Asks the browser to play frames as soon as they are decoded instead of buffering for smoothness. */
function requestMinimumLatency(receiver: RTCRtpReceiver) {
  const tunable = receiver as unknown as Record<string, unknown>
  if ('jitterBufferTarget' in receiver) {
    tunable.jitterBufferTarget = 0
  } else {
    tunable.playoutDelayHint = 0 // older Chromium
  }
}

/** Non-trickle ICE: wait until candidates are in the offer (fast on a LAN), with a timeout. */
function waitForIceGathering(peer: RTCPeerConnection): Promise<void> {
  if (peer.iceGatheringState === 'complete') {
    return Promise.resolve()
  }

  return new Promise((resolve) => {
    const done = () => {
      peer.removeEventListener('icegatheringstatechange', onChange)
      clearTimeout(timer)
      resolve()
    }
    const onChange = () => {
      if (peer.iceGatheringState === 'complete') done()
    }
    const timer = setTimeout(done, ICE_GATHERING_TIMEOUT_MS)
    peer.addEventListener('icegatheringstatechange', onChange)
  })
}
