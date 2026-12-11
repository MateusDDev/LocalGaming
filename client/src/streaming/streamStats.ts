// Turns RTCPeerConnection.getStats() into the few numbers that matter for game streaming.

export type StreamStats = {
  width: number
  height: number
  fps: number
  bitrateMbps: number
  /** Average time a frame waits in the browser's jitter buffer. */
  jitterBufferMs: number
  /**
   * What the browser is aiming for: the target covers network jitter plus its estimate of decode
   * and render time; the minimum is the part it will not go below (from network jitter alone).
   */
  jitterBufferTargetMs: number
  jitterBufferMinimumMs: number
  /** How irregularly packets arrive (RFC 3550 interarrival jitter). */
  networkJitterMs: number
  /** Times the picture froze (no new frame for much longer than usual). */
  freezes: number
  /** The buffer we asked the video receiver for, as the browser reports it back (null = unsupported). */
  requestedBufferMs: number | null
  /** Average time to decode one frame. */
  decodeMs: number
  /** Average time from a frame's first packet arriving to the frame being decoded (buffer + decode). */
  processingMs: number
  framesDecoded: number
  framesDropped: number
  packetsLost: number
  decoder: string
  /** Audio bitrate, or null when the stream has no audio track. */
  audioKbps: number | null
  audio: AudioHealth | null
  /** Network round trip measured with ping/pong on the control channel. */
  rttMs: number | null
}

/**
 * How much the browser had to fix the audio. On a clean link all of these stay near 0.
 * "Adjusted" = sped up or slowed down to follow the buffer (sounds like a wobble/siren when high);
 * "concealed" = invented to cover missing packets (sounds robotic).
 */
export type AudioHealth = {
  bufferMs: number
  /** How irregularly audio packets arrive: high here but not on video points to the PC, not the network. */
  jitterMs: number
  adjustedPct: number
  concealedPct: number
}

type InboundAudio = {
  bytesReceived?: number
  totalSamplesReceived?: number
  concealedSamples?: number
  silentConcealedSamples?: number
  insertedSamplesForDeceleration?: number
  removedSamplesForAcceleration?: number
  jitterBufferDelay?: number
  jitterBufferEmittedCount?: number
  jitter?: number
  timestamp: number
}

type InboundVideo = {
  frameWidth?: number
  frameHeight?: number
  framesPerSecond?: number
  bytesReceived?: number
  framesDecoded?: number
  framesDropped?: number
  packetsLost?: number
  totalDecodeTime?: number
  jitterBufferDelay?: number
  jitterBufferEmittedCount?: number
  totalProcessingDelay?: number
  jitterBufferTargetDelay?: number
  jitterBufferMinimumDelay?: number
  jitter?: number
  freezeCount?: number
  decoderImplementation?: string
  timestamp: number
}

export class StreamStatsSampler {
  private previous: InboundVideo | null = null
  private previousAudio: InboundAudio | null = null

  async sample(peer: RTCPeerConnection, rttMs: number | null): Promise<StreamStats | null> {
    const report = await peer.getStats()
    let current: InboundVideo | null = null
    let audio: InboundAudio | null = null
    report.forEach((entry) => {
      if (entry.type === 'inbound-rtp' && entry.kind === 'video') current = entry as InboundVideo
      if (entry.type === 'inbound-rtp' && entry.kind === 'audio') audio = entry
    })
    const beforeAudio = this.previousAudio
    this.previousAudio = audio
    const audioKbps = audioBitrate(beforeAudio, audio)
    const audioHealth = measureAudio(beforeAudio, audio)
    if (!current) return null

    const now: InboundVideo = current
    const before = this.previous
    this.previous = now

    const seconds = before ? (now.timestamp - before.timestamp) / 1000 : 0
    const delta = (key: keyof InboundVideo) =>
      before ? Number(now[key] ?? 0) - Number(before[key] ?? 0) : 0
    const framesDelta = delta('framesDecoded')
    const emittedDelta = delta('jitterBufferEmittedCount')

    return {
      width: now.frameWidth ?? 0,
      height: now.frameHeight ?? 0,
      fps: now.framesPerSecond ?? (seconds > 0 ? framesDelta / seconds : 0),
      bitrateMbps: seconds > 0 ? (delta('bytesReceived') * 8) / seconds / 1_000_000 : 0,
      jitterBufferMs: emittedDelta > 0 ? (delta('jitterBufferDelay') / emittedDelta) * 1000 : 0,
      jitterBufferTargetMs: emittedDelta > 0 ? (delta('jitterBufferTargetDelay') / emittedDelta) * 1000 : 0,
      jitterBufferMinimumMs: emittedDelta > 0 ? (delta('jitterBufferMinimumDelay') / emittedDelta) * 1000 : 0,
      networkJitterMs: (now.jitter ?? 0) * 1000,
      freezes: now.freezeCount ?? 0,
      requestedBufferMs: requestedBuffer(peer),
      decodeMs: framesDelta > 0 ? (delta('totalDecodeTime') / framesDelta) * 1000 : 0,
      processingMs: framesDelta > 0 ? (delta('totalProcessingDelay') / framesDelta) * 1000 : 0,
      framesDecoded: now.framesDecoded ?? 0,
      framesDropped: now.framesDropped ?? 0,
      packetsLost: now.packetsLost ?? 0,
      decoder: now.decoderImplementation ?? 'oculto pelo navegador',
      rttMs,
      audioKbps,
      audio: audioHealth,
    }
  }
}

function requestedBuffer(peer: RTCPeerConnection): number | null {
  const receiver = peer.getReceivers().find((r) => r.track.kind === 'video') as unknown as
    | Record<string, unknown>
    | undefined
  if (!receiver) return null
  const value = receiver.jitterBufferTarget ?? receiver.playoutDelayHint
  if (typeof value !== 'number') return null
  return receiver.jitterBufferTarget !== undefined ? value : value * 1000
}

function audioBitrate(before: InboundAudio | null, audio: InboundAudio | null): number | null {
  if (!audio) return null
  if (!before) return 0
  const seconds = (audio.timestamp - before.timestamp) / 1000
  return seconds > 0 ? (((audio.bytesReceived ?? 0) - (before.bytesReceived ?? 0)) * 8) / seconds / 1000 : 0
}

function measureAudio(before: InboundAudio | null, audio: InboundAudio | null): AudioHealth | null {
  if (!audio || !before) return null
  const d = (key: keyof InboundAudio) => Number(audio[key] ?? 0) - Number(before[key] ?? 0)
  const samples = d('totalSamplesReceived')
  const emitted = d('jitterBufferEmittedCount')
  if (samples <= 0) return null
  const percent = (value: number) => (100 * value) / samples
  return {
    bufferMs: emitted > 0 ? (d('jitterBufferDelay') / emitted) * 1000 : 0,
    jitterMs: (audio.jitter ?? 0) * 1000,
    adjustedPct: percent(d('insertedSamplesForDeceleration') + d('removedSamplesForAcceleration')),
    concealedPct: percent(d('concealedSamples') - d('silentConcealedSamples')),
  }
}
