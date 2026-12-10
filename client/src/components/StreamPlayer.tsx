import { useEffect, useRef } from 'react'

type Props = { stream: MediaStream | null; muted: boolean }

export function StreamPlayer({ stream, muted }: Props) {
  const videoRef = useRef<HTMLVideoElement>(null)

  useEffect(() => {
    if (videoRef.current) videoRef.current.srcObject = stream
  }, [stream])

  // One <video> plays both tracks. They are not lip-synced on purpose (see separateSyncGroups).
  // Playing with sound is allowed because the user clicked (or pressed A) to connect.
  return <video ref={videoRef} className="player" autoPlay playsInline muted={muted} disablePictureInPicture />
}
