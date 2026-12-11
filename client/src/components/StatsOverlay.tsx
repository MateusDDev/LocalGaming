import type { StreamStats } from '../streaming/streamStats'

type Props = { stats: StreamStats }

type Row = [label: string, value: string, tone?: Tone]
type Tone = 'good' | 'warn' | 'bad'

/** Technical panel, grouped by where the time goes: picture, network, sound. */
export function StatsOverlay({ stats }: Props) {
  const groups: [string, Row[]][] = [
    [
      'Vídeo',
      [
        ['Resolução', `${stats.width}×${stats.height}`],
        ['FPS', stats.fps.toFixed(0), stats.fps >= 55 ? 'good' : stats.fps >= 30 ? 'warn' : 'bad'],
        ['Bitrate', `${stats.bitrateMbps.toFixed(1)} Mbps`],
        ['Decodificação', `${stats.decodeMs.toFixed(1)} ms`, threshold(stats.decodeMs, 16, 33)],
        ['Chegada → imagem pronta', `${stats.processingMs.toFixed(0)} ms`, threshold(stats.processingMs, 30, 60)],
        ['Decoder', stats.decoder],
      ],
    ],
    [
      'Rede',
      [
        ['Ida e volta', stats.rttMs === null ? '—' : `${stats.rttMs.toFixed(0)} ms`, stats.rttMs === null ? undefined : threshold(stats.rttMs, 15, 40)],
        ['Variação (jitter)', `${stats.networkJitterMs.toFixed(1)} ms`, threshold(stats.networkJitterMs, 5, 15)],
        [
          'Buffer real · alvo · mín.',
          `${stats.jitterBufferMs.toFixed(0)} · ${stats.jitterBufferTargetMs.toFixed(0)} · ${stats.jitterBufferMinimumMs.toFixed(0)} ms`,
          threshold(stats.jitterBufferMs, 20, 60),
        ],
        ['Buffer pedido', stats.requestedBufferMs === null ? 'não suportado' : `${stats.requestedBufferMs.toFixed(0)} ms`],
        ['Perdas', `${stats.framesDropped} frames · ${stats.packetsLost} pacotes · ${stats.freezes} travadas`],
      ],
    ],
    [
      'Áudio',
      [
        ['Bitrate', stats.audioKbps === null ? 'sem áudio' : `${stats.audioKbps.toFixed(0)} kbps`],
        ['Buffer', stats.audio ? `${stats.audio.bufferMs.toFixed(0)} ms` : '—', stats.audio ? threshold(stats.audio.bufferMs, 60, 120) : undefined],
        ['Variação (jitter)', stats.audio ? `${stats.audio.jitterMs.toFixed(1)} ms` : '—', stats.audio ? threshold(stats.audio.jitterMs, 10, 30) : undefined],
        [
          'Ajustado · preenchido',
          stats.audio ? `${stats.audio.adjustedPct.toFixed(1)}% · ${stats.audio.concealedPct.toFixed(1)}%` : '—',
          stats.audio ? threshold(stats.audio.adjustedPct + stats.audio.concealedPct, 1, 5) : undefined,
        ],
      ],
    ],
  ]

  return (
    <aside className="stats" aria-label="Estatísticas da transmissão">
      {groups.map(([title, rows]) => (
        <section key={title}>
          <h2>{title}</h2>
          <dl>
            {rows.map(([label, value, tone]) => (
              <div key={label}>
                <dt>{label}</dt>
                <dd className={tone ? `tone-${tone}` : undefined}>{value}</dd>
              </div>
            ))}
          </dl>
        </section>
      ))}
    </aside>
  )
}

function threshold(value: number, good: number, warn: number): Tone {
  return value <= good ? 'good' : value <= warn ? 'warn' : 'bad'
}
