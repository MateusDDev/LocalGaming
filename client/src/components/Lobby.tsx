import { useEffect, useState } from 'react'
import { isGamepadApiAvailable } from '../input/gamepadSender'
import { useLobbyGamepad } from '../input/useLobbyGamepad'
import { AlertIcon, GamepadIcon, LockIcon } from './Icons'

type Props = {
  connecting: boolean
  error: string | null
  onConnect: () => void
}

/** First screen: what this is, one clear action, and whether the controller will work here. */
export function Lobby({ connecting, error, onConnect }: Props) {
  const gamepadName = useLobbyGamepad(!connecting, onConnect)
  const secure = isGamepadApiAvailable()
  const httpsUrl = useHttpsUrl(!secure)

  return (
    <section className="lobby" aria-live="polite">
      <div className="lobby-card">
        <div className="brand">
          <span className="brand-mark">
            <GamepadIcon size={30} />
          </span>
          <div>
            <h1>LocalGaming</h1>
            <p className="tagline">Os jogos do seu PC em qualquer tela da casa.</p>
          </div>
        </div>

        {error && (
          <p className="notice notice-error" role="alert">
            <AlertIcon size={18} />
            <span>{error}</span>
          </p>
        )}

        {connecting ? (
          <div className="connecting">
            <span className="spinner" aria-hidden="true" />
            <span>Conectando ao PC…</span>
          </div>
        ) : (
          <button className="primary" autoFocus onClick={onConnect}>
            {error ? 'Tentar de novo' : 'Conectar ao PC'}
          </button>
        )}

        <ul className="checklist">
          {secure ? (
            <li className="ok">
              <LockIcon size={16} />
              <span>Conexão segura: controles liberados</span>
            </li>
          ) : (
            <li className="warn">
              <AlertIcon size={16} />
              <span>
                Sem HTTPS o navegador bloqueia controles.
                {httpsUrl && (
                  <>
                    {' '}
                    Use <a href={httpsUrl}>{httpsUrl}</a> e aceite o aviso do certificado.
                  </>
                )}
              </span>
            </li>
          )}
          {secure && (
            <li className={gamepadName ? 'ok' : 'muted'}>
              <GamepadIcon size={16} />
              <span>
                {gamepadName ? (
                  <>
                    {gamepadName} pronto · aperte <kbd>A</kbd> para conectar
                  </>
                ) : (
                  'Ligue o controle e aperte qualquer botão'
                )}
              </span>
            </li>
          )}
        </ul>
      </div>
      <p className="lobby-footer">Rede local · vídeo H.264 · áudio Opus · WebRTC</p>
    </section>
  )
}

function useHttpsUrl(needed: boolean): string | null {
  const [url, setUrl] = useState<string | null>(null)
  useEffect(() => {
    if (!needed) return
    fetch('/api/info')
      .then((r) => r.json() as Promise<{ httpsPort: number }>)
      .then((info) => setUrl(`https://${location.hostname}:${info.httpsPort}`))
      .catch(() => setUrl(null))
  }, [needed])
  return url
}
