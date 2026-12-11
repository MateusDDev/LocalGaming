# LocalGaming

Streaming de jogos na rede local: o PC captura e codifica a tela na GPU, e qualquer navegador da casa assiste via WebRTC.
Visão completa e roadmap em [docs/projeto.md](docs/projeto.md). Conceitos (codec, keyframe, RTP, WebRTC…) explicados do zero em [docs/conceitos.md](docs/conceitos.md).

**Estado atual: Etapas 1 e 2.** Desktop 1080p/60 fps (encoder de hardware AMD, AMF), o som do PC (Opus 128 kbps) e controles: cada controle ligado ao celular/notebook vira um controle de Xbox 360 virtual no PC (VIIPER).

## Começar

No PC em que os jogos rodam, na pasta do projeto, dê dois cliques em **`LocalGaming.cmd`** (ou rode no terminal):

```powershell
.\LocalGaming.cmd
```

O script confere cada requisito e **pergunta antes de instalar** o que faltar: FFmpeg, .NET 10 SDK e Node.js (pelo winget), o VIIPER para os controles (da release oficial, com a assinatura digital conferida), a compilação em `dist\` e a regra de firewall. Os passos que precisam de administrador abrem a janela de permissão do Windows só para aquele passo. No fim, o servidor sobe na mesma janela com um painel:

- os endereços para abrir em outros dispositivos;
- a **senha** desta execução e um **link com a senha** (para mandar a quem vai jogar), mais um **QR code** desse link para a câmera do celular;
- teclas: **Q** encerra, **U** mostra os endereços de novo, **S** mostra clientes e controles conectados.

| Opção | Para quê |
|---|---|
| `.\LocalGaming.cmd -Rebuild` | recompilar depois de atualizar o código (`git pull`) |
| `.\LocalGaming.cmd -NoStart` | só preparar, sem iniciar |
| `.\LocalGaming.cmd -Yes` | responder "sim" a tudo |

Nas próximas vezes, o mesmo `LocalGaming.cmd` só confere e inicia (sem recompilar).

### No celular, TV ou notebook

- `https://<ip-do-pc>:5443`: **com controle**. Na primeira vez, cada dispositivo mostra um aviso de segurança (o certificado é gerado pelo próprio PC, não por uma autoridade conhecida): escolha *Avançado → Continuar*.
- `http://<ip-do-pc>:5080`: só vídeo e som, para TVs que não aceitam o aviso (sem HTTPS o navegador não libera controles).

### Senha

Cada vez que o servidor sobe, ele gera uma senha nova (um GUID aleatório). Sem ela, ninguém assiste nem joga, mesmo estando na sua rede. Ao fechar o servidor, a senha antiga deixa de valer, então quem a recebeu não entra mais na próxima vez.

- **Link com a senha** (`https://<ip-do-pc>:5443/#key=...`): abre a página já com a senha preenchida. O que vem depois do `#` nunca é enviado ao servidor, e a página o apaga da barra de endereço.
- **Digitando:** cole a senha no campo da tela inicial. Tanto faz com ou sem hífens, maiúsculas ou minúsculas.
- O navegador lembra a senha até ela mudar. Se aparecer "Senha incorreta", o servidor foi reiniciado: peça a nova.
- Pelo endereço `http://` (porta 5080), a senha trafega sem criptografia na rede local. O vídeo e o som são sempre criptografados pelo WebRTC.

Toque em **Conectar ao PC**, ou aperte **A** no controle. No celular, jogue com ele deitado: em tela cheia, a imagem fica travada na horizontal. Atalhos no teclado: **S** estatísticas, **M** som, **F** tela cheia.

Para conferir o PC a qualquer momento, sem instalar nada: `powershell -ExecutionPolicy Bypass -File scripts\check-server-pc.ps1`.

## Desenvolvimento

```powershell
cd client; npm install; npm run build   # gera o site em server/src/LocalGaming.Server/wwwroot
cd ../server; dotnet run --project src/LocalGaming.Server
```

Desenvolvendo o cliente: rode o servidor e, em outro terminal, `cd client; npm run dev` (o Vite repassa `/api` para a porta 5080).
Rodando com `dotnet run`, o executável fica em `bin\Debug\...`: o Windows pede uma regra de firewall própria para ele (libere em **redes privadas**).

## Instalação manual (o que o script faz)

O servidor roda **no mesmo Windows em que o jogo roda**: é ali que ele captura tela e som e injeta o controle.

1. **Driver de vídeo** atualizado (o encoder de hardware, AMF na AMD, vem dele).
2. **Ferramentas:** `winget install Gyan.FFmpeg`, `winget install Microsoft.DotNet.SDK.10`, `winget install OpenJS.NodeJS.LTS` (feche e abra o terminal depois).
3. **VIIPER**, abaixo.
4. **Compilar:** `cd client; npm ci; npm run build` e `dotnet publish server\src\LocalGaming.Server -c Release -o dist`.
5. **Firewall** (PowerShell como administrador, na raiz do projeto). A regra é por programa, porque o vídeo usa portas UDP variadas, e vale só em rede **Privada**:
   ```powershell
   New-NetFirewallRule -DisplayName "LocalGaming Server" -Direction Inbound -Action Allow -Profile Private -Program "$PWD\dist\LocalGaming.Server.exe"
   ```
6. **Rodar:** `cd dist; .\LocalGaming.Server.exe`.

### VIIPER (controle virtual): precisa de administrador e reinício
O VIIPER **não está no winget**, apesar do que a documentação dele diz. Use a release oficial:

1. Baixe `viiper-windows-amd64.exe` (v0.9.0, ~13,5 MB) em https://github.com/Alia5/VIIPER/releases/latest
2. Confira a assinatura digital do arquivo (deve aparecer `Valid`):
   ```powershell
   Get-AuthenticodeSignature .\viiper-windows-amd64.exe | Format-List Status, SignerCertificate
   ```
3. Num PowerShell **como administrador**, na pasta do download:
   ```powershell
   .\viiper-windows-amd64.exe install
   ```
   Aceite a instalação do driver **usbip-win2** (é o único componente de kernel, e é assinado). Se perguntar sobre *Autostart*, responda **não**: o servidor do LocalGaming é quem vai iniciá-lo.
4. **Reinicie o PC.**

O VIIPER fica em `%LOCALAPPDATA%\VIIPER\viiper.exe`. O servidor do LocalGaming o inicia sozinho, escutando só em `127.0.0.1`, e o encerra ao sair. Deixe o *Autostart* do VIIPER desligado: iniciado por fora, ele escuta na rede inteira por padrão (o servidor avisa no log se encontrar um assim).

## Configuração

`server/src/LocalGaming.Server/appsettings.json`, seção `Capture:Ffmpeg`:

| Chave | Padrão | |
|---|---|---|
| `Encoder` | `h264_amf` | `h264_nvenc`, `h264_qsv` ou `libx264` (CPU) |
| `MonitorIndex` | `0` | qual monitor capturar |
| `Framerate` | `60` | |
| `BitrateKbps` | `10000` | |
| `RateBufferFrames` | `1` | quanto um frame pode passar da média. 1 = frames de tamanho parecido, menos atraso no celular |
| `KeyFrameIntervalFrames` | `60` | quem entra no meio espera no máximo isso por uma imagem |
| `OutputSize` | vazio | ex.: `1280x720` para reduzir a resolução na GPU |

Seção `Capture:Audio`:

| Chave | Padrão | |
|---|---|---|
| `Enabled` | `true` | `false` desliga o áudio (o cliente continua funcionando) |
| `BitrateKbps` | `128` | Opus estéreo |
| `FrameDurationMs` | `10` | tamanho de cada pacote Opus: 10 ou 20 ms |

Seção `Hosting`:

| Chave | Padrão | |
|---|---|---|
| `HttpPort` | `5080` | só vídeo e som |
| `HttpsPort` | `5443` | necessário para controles |
| `CertificatePath` | vazio | vazio = `%LOCALAPPDATA%\LocalGaming\https.pfx`. O certificado é criado sozinho e refeito se o IP do PC mudar |

Seção `Input`:

| Chave | Padrão | |
|---|---|---|
| `Enabled` | `true` | `false` ignora controles (e não inicia o VIIPER) |
| `AcceptFromThisPc` | `false` | aceitar controles de um navegador aberto no próprio PC servidor. Fica desligado porque esse navegador enxerga os controles virtuais e os reenviaria ao servidor, e cada toque viraria vários |
| `Viiper:ExecutablePath` | vazio | vazio = `%LOCALAPPDATA%\VIIPER\viiper.exe` |
| `Viiper:ApiPort` / `UsbPort` | `3242` / `3241` | o servidor inicia o VIIPER escutando só em `127.0.0.1` |

## Quando algo parece errado

O terminal do servidor avisa quando o controle ou o áudio atrasam, e aponta de onde veio o atraso:

| Aviso | O que significa | O que fazer |
|---|---|---|
| `... ms without data, the browser sent them ... ms apart: delayed on the way (network)` | o navegador enviou em dia, mas as mensagens atrasaram no caminho | Wi-Fi de 5 GHz, ficar perto do roteador ou usar cabo. Num notebook, o Bluetooth do controle e o Wi-Fi de 2,4 GHz dividem a mesma antena |
| `... the browser itself sent nothing ...` | o próprio navegador parou de enviar | deixe a aba do jogo visível e em primeiro plano |
| `a button was held ... ms here but ... ms on the controller` | o "soltar" chegou atrasado: no jogo, o botão ficou apertado mais tempo do que você segurou. Em menus, isso vira vários passos | as mesmas dicas de rede acima |
| `Audio capture was held up ...` | o próprio PC atrasou a captura do som (jogo pesado) | fechar programas em segundo plano |

Nas estatísticas da página, uma **variação (jitter)** alta no áudio e no vídeo ao mesmo tempo aponta para a rede. Se só o áudio varia, a causa está no PC.

O servidor e o FFmpeg rodam com prioridade *acima do normal*, para o jogo não atrasar a captura.

## Arquitetura

```
FFmpeg (ddagrab → h264_amf)            WASAPI loopback → Opus (Concentus)
   │ IEncodedVideoSource                   │ IEncodedAudioSource        ← trocáveis
AnnexBAccessUnitReader (frames por AUD)    │
   │ EncodedVideoFrame                     │ EncodedAudioFrame
MediaBroadcaster<T>                     ← 1 fonte → N players; liga/desliga a captura sozinho
   │ MediaSubscription<T> (fila por player, descarta até o próximo keyframe se atrasar)
WebRtcViewerSession (SIPSorcery)        ← 1 por cliente: vídeo + áudio RTP + DataChannel "control"
   │ sinalização WHEP: POST /api/whep (SDP) · DELETE /api/whep/{id}
   │                    ▲ DataChannel: GamepadMessage (estado completo do controle)
Cliente React (client/)                 ← RTCPeerConnection recvonly + estatísticas + Gamepad API

Controle, no sentido inverso:
Gamepad API (navegador) → GamepadMessage → RemoteGamepads (1 controle virtual por controle do cliente,
   solta tudo após 500 ms de silêncio) → IVirtualGamepad ← ViiperGamepad (Xbox 360) → VIIPER → XInput → jogo
```

- `server/src/LocalGaming.Core`: sem dependências. Contratos de vídeo e áudio, divisor H.264, broadcaster e protocolo do canal de controle (`Protocol/ControlMessages.cs`, espelhado em `client/src/protocol/messages.ts`).
- `server/src/LocalGaming.Server`: o host (só Windows). `Capture/Ffmpeg` (vídeo), `Capture/Audio` (áudio), `Input/` (controles e VIIPER), `Streaming/WebRtc/` (sessões), `Hosting/` (HTTPS e processos filhos), `Api/` (endpoints).
- Próximas etapas entram como pastas novas no Server (ex.: `Games/`) e mensagens novas no protocolo. A sinalização e o DataChannel já existem, então não mudam.

## Limitações conhecidas (para as próximas etapas)

- O áudio é tudo o que toca na saída padrão do Windows (inclusive notificações). Dá para capturar só o processo do jogo depois (`WasapiRecorderBuilder.WithProcessLoopback`).
- O som continua tocando no PC também.
- Testando no próprio PC com som ligado, a aba reproduz o stream e o loopback captura de novo: vira eco. Teste o áudio em outro dispositivo, ou deixe a aba no mudo.
- O certificado HTTPS é autoassinado: cada dispositivo mostra um aviso na primeira vez. TVs que não deixam continuar só funcionam em HTTP (sem controle).
- Sem vibração (rumble) ainda: o VIIPER entrega o pedido de vibração do jogo, falta repassar ao navegador.
- Controles com mapeamento não "standard" no navegador podem vir com botões trocados (a tela avisa).
- Com a aba em segundo plano, o navegador para de ler o controle; o servidor solta os botões depois de 500 ms.
- O vídeo usa a extensão playout-delay 0/0: o navegador mostra cada frame assim que decodifica, sem buffer de suavização. Num Wi-Fi ruim, a imagem pode "tremer" em vez de atrasar.
- Áudio e vídeo não são sincronizados pelo navegador (de propósito, para ter menos atraso). Saem juntos do PC, então ficam praticamente alinhados.
- Keyframes saem com menos qualidade (buffer do encoder de 1 frame) e a imagem se refina em poucos frames. Suba `RateBufferFrames` se a imagem "pulsar" a cada segundo.
- Sem pedido de keyframe sob demanda (PLI): após perda de pacotes, a imagem se recupera no próximo keyframe (≤ 1 s).
- Uma queda breve do Wi-Fi encerra a sessão ("Conexão perdida"); é preciso clicar em Reconectar.
- O SDP anuncia H.264 nível 3.1, mas o stream é 4.2. No Chrome desktop isso não importa; se um dispositivo conectar e ficar com tela preta, é o primeiro suspeito.
- **Uma senha só, para todos:** quem tem a senha da execução atual assiste e joga. Não há como expulsar uma pessoa sem reiniciar o servidor. Não exponha as portas 5080/5443 para a internet.
