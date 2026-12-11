// The server's password (a new one every time it starts). It arrives in the link the host shares
// (https://pc:5443/#key=...) or is typed in the lobby, and is remembered by this browser.
// The part after # is never sent to the server, so the key does not end up in any request log.

const STORAGE_KEY = 'localgaming.accessKey'

/** Key from the link if there is one (then removed from the address bar), else the remembered one. */
export function initialAccessKey(): string {
  const fromLink = new URLSearchParams(location.hash.slice(1)).get('key')
  if (fromLink) {
    saveAccessKey(fromLink)
    history.replaceState(null, '', location.pathname + location.search)
    return normalize(fromLink)
  }
  return localStorage.getItem(STORAGE_KEY) ?? ''
}

export function saveAccessKey(key: string) {
  localStorage.setItem(STORAGE_KEY, normalize(key))
}

/** Accepts the GUID with or without dashes/braces and in any case, as people paste it. */
export function normalize(key: string): string {
  return key.trim().replace(/[{}\s-]/g, '').toLowerCase()
}

/** Thrown when the server refuses the key (wrong, or from before a restart). */
export class AccessDeniedError extends Error {
  constructor() {
    super('Senha incorreta. Se o servidor foi reiniciado, a senha mudou: peça a nova.')
  }
}
