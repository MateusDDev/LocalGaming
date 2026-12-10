# Conceitos: do pixel ao navegador

Material de estudo do projeto. Cada seção usa só o que veio antes dela, e aponta onde o conceito aparece no código.

---

## 1. O que é uma imagem para o computador

**Pixel:** um ponto da tela. Cada pixel guarda a cor em números, normalmente 4 bytes: **B**lue, **G**reen, **R**ed e **A**lpha (transparência), cada um de 0 a 255. Esse formato se chama **BGRA**.

**Frame:** uma imagem inteira da tela. Numa tela 1920×1080:

```
1920 × 1080 = 2.073.600 pixels
2.073.600 × 4 bytes = 8,3 MB por frame
```

**FPS (frames por segundo):** vídeo é uma sequência rápida de frames. A 60 fps:

```
8,3 MB × 60 = ~500 MB por segundo = ~4 Gbps
```

Um Wi-Fi doméstico bom entrega na prática uns 100–400 Mbps. O vídeo cru precisa de **10 a 40 vezes mais** do que a rede aguenta. Sem compressão, o projeto é impossível.

É essa imagem crua que o `ddagrab` (a captura) entrega: um frame BGRA a cada 16 ms, que ainda fica na memória da GPU.

---

## 2. Comprimir, codificar, codec, encoder

### Comprimir
Representar a mesma informação com menos bytes:

- **Sem perda (lossless):** como o ZIP. O resultado é idêntico bit a bit. Para vídeo, isso reduz pouco.
- **Com perda (lossy):** como o JPEG. Joga fora detalhes que o olho humano quase não percebe. Reduz **centenas de vezes**. Vídeo sempre usa esse tipo.

### Codificar (encode) e decodificar (decode)
**Codificar** é transformar a informação em outro formato. Aqui o formato de destino é comprimido, então "codificar o frame" e "comprimir o frame" querem dizer a mesma coisa na prática. **Decodificar** é o caminho inverso: transformar de volta em pixels para exibir.

### Codec
A palavra vem de **co**dificador + **dec**odificador, mas hoje se usa para falar do **formato**: as regras de como os bytes comprimidos são organizados. **H.264** é um codec. HEVC (H.265), AV1 e VP9 são outros. Para áudio, **Opus** e AAC.

### Encoder e decoder
O **programa ou hardware** que de fato faz o trabalho seguindo as regras do codec.

| Mundo ZIP | Mundo vídeo |
|---|---|
| Formato `.zip` | Codec **H.264** |
| WinRAR, 7-Zip, Windows (programas diferentes que geram o mesmo `.zip`) | **Encoders**: `h264_amf` (chip da AMD), `h264_nvenc` (NVIDIA), `libx264` (CPU) |
| Quem abre o `.zip` | **Decoder**: o chip de vídeo do celular ou o navegador |

Por isso o config troca o **encoder** sem mudar o **codec**:

```json
// server/src/LocalGaming.Server/appsettings.json
"Encoder": "h264_amf",    // ou "libx264" para usar a CPU: mesmo formato, outro "programa"
```

### Encoder de hardware vs software
GPUs modernas têm um **circuito dedicado** só para codificar vídeo (na AMD se chama VCN), separado da parte que roda os jogos. **AMF** é a biblioteca da AMD para conversar com esse circuito. Ele é muito rápido (2–5 ms por frame) e quase não rouba desempenho do jogo nem da CPU. O `libx264` faz a mesma coisa na CPU: comprime um pouco melhor, mas pesa no processador.

```csharp
// Capture/Ffmpeg/FfmpegArguments.cs
"h264_amf" =>
[
    "-c:v", "h264_amf",              // codificador: o chip da AMD
    "-usage", "ultralowlatency",     // prioriza velocidade, não qualidade máxima
    "-b:v", bitrate,                 // quantos bits por segundo ele pode usar
    ...
],
```

### Bitrate
O "orçamento" de bits por segundo que o encoder pode gastar (configuramos 10 Mbps).
- **Bitrate maior:** imagem mais nítida, mas exige mais da rede.
- **Bitrate menor:** cabe em rede ruim, mas aparecem quadradinhos ("artefatos") em cenas com muito movimento.

O stream da POC mediu ~6,5 Mbps. Saindo de ~4.000 Mbps crus, é uma compressão de **~600 vezes**.

---

## 3. Como o vídeo consegue comprimir tanto

### Truque 1: o olho liga mais para brilho do que para cor
O encoder converte BGRA para **YUV**: Y é o brilho e U e V são a cor. Depois guarda a cor em resolução menor (um valor de cor para cada bloco de 2×2 pixels): é o **4:2:0**. Isso reduz o frame de 4 para 1,5 bytes por pixel, sem diferença visível. O `ffprobe` mostra isso como `pix_fmt=yuvj420p`.

### Truque 2: dentro do frame (como o JPEG)
O encoder divide a imagem em blocos. Áreas lisas viram "bloco quase todo azul" em poucos bytes. Detalhes finos que o olho não percebe são descartados. É aqui que existe perda.

### Truque 3: entre frames (o mais importante)
De um frame para o próximo, quase tudo é igual. Então o encoder manda só a **diferença**: "este bloco é igual ao do frame anterior, só que 3 pixels para a direita". Isso se chama **compensação de movimento**.

| Tipo | O que é | Tamanho típico |
|---|---|---|
| **I-frame / IDR (keyframe)** | Imagem completa, independente | Grande (dezenas de KB) |
| **P-frame** | "O anterior, com estas mudanças" | Pequeno (poucos KB) |
| **B-frame** | Usa o anterior **e o próximo** | Menor ainda, mas exige esperar o próximo frame → **mais latência** |

Analogia: um *flipbook*. A primeira página é um desenho completo (o keyframe). Nas seguintes você só anota "a bola andou um pouco". Se você perde uma página de anotações, as próximas ficam erradas até aparecer outro desenho completo.

```csharp
// Capture/Ffmpeg/FfmpegArguments.cs
"-bf", "0",          // zero B-frames: nunca esperar um frame futuro (latência)
"-g", gop,           // um keyframe a cada 60 frames (1 por segundo) — o "GOP"
"-forced_idr", "1",  // e que seja IDR: um "recomeço" completo
```

O keyframe periódico serve a quem **entra no meio** (precisa de uma imagem completa para começar) e a quem **perdeu pacotes** (a imagem se conserta no próximo keyframe).

---

## 4. O que sai do encoder (o "bitstream")

O encoder não entrega "frames prontos". Ele entrega um **fluxo contínuo de bytes**, o bitstream, que o FFmpeg escreve no `stdout`.

Dentro desse fluxo, o H.264 organiza tudo em pedaços chamados **NAL units**. Cada um começa com o **start code** `00 00 01`, seguido de um byte que diz o tipo do pedaço:

| Tipo | Nome | Para que serve |
|---|---|---|
| 7 | **SPS** | "Manual de instruções": resolução, perfil… |
| 8 | **PPS** | Mais configurações de decodificação |
| 5 | **IDR** | Fatia de um keyframe |
| 1 | Slice | Fatia de um frame P |
| 9 | **AUD** | "Aqui começa um frame novo" (separador) |

Esse formato "start code + NAL" se chama **Annex B**. A sequência real do encoder da RX 6600 foi:

```
|SPSPI|.|.|.|.|.|...|SPI|.|.|
 | = AUD (começo de frame)   S = SPS   P = PPS   I = keyframe   . = frame P
```

O WebRTC precisa enviar **um frame por vez**, mas o fluxo chega em pedaços arbitrários. O `AnnexBAccessUnitReader` procura os start codes e corta a cada AUD:

```csharp
// LocalGaming.Core/Video/H264/AnnexBAccessUnitReader.cs (simplificado)
if (_buffer[i] == 0 && _buffer[i + 1] == 0 && _buffer[i + 2] == 1)   // achou 00 00 01
{
    var nalType = _buffer[i + 3] & 0x1F;          // os 5 bits finais = tipo do NAL
    if (nalType == NalTypeAud)                     // 9: começou um frame novo...
        completed.Add(_buffer[0..i]);              // ...então o anterior está completo
    else if (nalType == NalTypeIdr)                // 5: este frame é keyframe
        _currentHasIdr = true;
}
```

Só pelos bytes, o frame N só está completo quando o N+1 começa: isso custaria um frame de atraso (16 ms). Para não esperar, o FFmpeg escreve cada frame inteiro numa única escrita (`-avioflags direct`). No Windows, os bytes de uma escrita ainda em andamento contam como "disponíveis" no pipe; então, se logo depois de uma leitura o pipe está vazio, o frame acabou e já pode sair:

```csharp
// FfmpegVideoSource.cs (simplificado)
if (PipeBytesAvailable(pipe) == 0 && reader.TryCompleteCurrent(out var frame))
    onFrame(frame);   // não espera o AUD do próximo frame
```

Medido: 100% dos frames saem assim, nenhum cortado (o servidor avisa no log se um dia acontecer).

Os AUDs e o SPS/PPS repetido são pedidos com filtros:

```csharp
"-bsf:v", "dump_extra=freq=keyframe,h264_metadata=aud=insert",
//          ↑ SPS/PPS antes de cada keyframe     ↑ AUD no início de cada frame
```

**Perfil (profile):** o H.264 tem "dialetos". **Constrained Baseline** é o mais simples, e qualquer celular, TV ou navegador decodifica.

**Codec ≠ container:** `.mp4` e `.mkv` são **containers**, caixas que guardam vídeo, áudio, legendas e índices. Em streaming ao vivo enviamos o H.264 "cru" (`-f h264`) e o próprio WebRTC empacota.

---

## 5. Mandando pela rede

### Pacotes
Redes transportam pacotes de ~1.500 bytes no máximo (o WebRTC usa ~1.200). Um frame de ~13 KB vira ~11 pacotes; um keyframe vira bem mais.

### UDP vs TCP
- **TCP** (HTTP, por exemplo): garante que tudo chega e em ordem. Se um pacote se perde, **tudo para** até ele ser reenviado.
- **UDP:** manda e não garante nada.

Em jogo, um frame atrasado é inútil: o próximo já está chegando. Por isso streaming usa UDP.

### RTP
O formato dos pacotes de mídia em cima do UDP. Cada pacote leva um **número de sequência** (para detectar perda e desordem) e um **timestamp** (quando exibir). O vídeo conta o tempo em **90.000 ticks por segundo**; a 60 fps, cada frame avança 1.500 ticks:

```csharp
// Streaming/WebRtc/WebRtcViewerSession.cs
var rtpTimestamp = (uint)(long)(frame.Timestamp.TotalSeconds * RtpVideoClockRate); // 90_000
_peer.SendVideoAt(rtpTimestamp, frame.Data);   // a SIPSorcery quebra o frame em pacotes RTP
```

### WebRTC: o "kit completo"

**1. SDP: a negociação.** Antes de qualquer mídia, os dois lados trocam um texto descrevendo o que suportam (simplificado):

```
m=video 9 UDP/TLS/RTP/SAVPF 96                          ← "quero um canal de vídeo"
a=rtpmap:96 H264/90000                                  ← "codec H.264, relógio de 90 kHz"
a=fmtp:96 packetization-mode=1;profile-level-id=42e01f  ← "perfil baseline"
a=recvonly                                              ← "eu só recebo"
m=application 9 UDP/DTLS/SCTP webrtc-datachannel        ← "e quero um canal de mensagens"
```

O navegador manda a **oferta**, o servidor responde com a **resposta**. É a única coisa que passa por HTTP:

```ts
// client/src/streaming/whepClient.ts
await peer.setLocalDescription(await peer.createOffer())   // monta a oferta
const response = await fetch('/api/whep', {                 // envia ao servidor
  method: 'POST', body: peer.localDescription!.sdp })
await peer.setRemoteDescription({ type: 'answer', sdp: await response.text() })
```

Esse jeito de trocar SDP por HTTP é um padrão chamado **WHEP**.

**2. ICE: "por onde a gente se fala?"** Cada lado lista seus endereços possíveis (**candidatos**: IP + porta) e testa combinações até uma funcionar. Pela internet precisaria de STUN/TURN; na rede local, não:

```ts
new RTCPeerConnection({ iceServers: [] })   // rede local: sem STUN/TURN
```

**3. DTLS/SRTP: criptografia.** Obrigatória no WebRTC. Mesmo na rede local, a mídia trafega cifrada.

**4. DataChannel: mensagens arbitrárias.** Um canal de texto/bytes dentro da mesma conexão. Leva o ping (medição de latência) e vai levar o controle:

```ts
const control = peer.createDataChannel('control')
control.send(JSON.stringify({ type: 'ping', sequence: 1, clientTime: performance.now() }))
```

---

## 6. Do outro lado: decodificar e exibir

1. **Jitter buffer:** os pacotes chegam com intervalos irregulares (2 ms, 20 ms, 5 ms…). O navegador segura alguns milissegundos para exibir com ritmo constante. Mais buffer deixa tudo mais suave e mais atrasado; pedimos o mínimo:

   ```ts
   tunable.jitterBufferTarget = 0   // "exiba assim que der" — mediu ~10 ms
   ```

   O buffer se adapta ao **pior caso** recente. Se um frame demora muito mais que os outros para chegar, o navegador passa a segurar **todos** os frames por esse tempo. No celular isso chegou a 135 ms, e o culpado era o tamanho dos keyframes (próximo item).

### Playout-delay: "não segure nada"

Pedir `jitterBufferTarget = 0` não basta: o navegador ainda calcula um **alvo** próprio (variação da rede + estimativa de decodificação) e segura os frames até ele. No celular, isso deu ~120 ms mesmo com rede rápida.

A extensão RTP **playout-delay** vai dentro de cada pacote de vídeo e diz "atraso mínimo 0, máximo 0". O Chrome então mostra cada frame assim que ele é decodificado. É o que os serviços de jogo na nuvem usam. O SIPSorcery não tem essa extensão pronta, então ela foi escrita em `PlayoutDelayExtension.cs`, com 4 bytes por pacote:

```
0x52 0x00 0x00 0x00
 │    └──────────┴─ 12 bits de mínimo + 12 bits de máximo (unidades de 10 ms) = 0 e 0
 └─ id 5 (o que o Chrome escolheu no offer) << 4 | (tamanho 3 - 1)
```

Medido no PC: buffer real de ~10 ms para 0 ms. O custo: se a rede atrasar um frame, ele aparece atrasado em vez de a imagem ficar suave com atraso constante. Para jogo, quase sempre vale a pena.

### Keyframes grandes e o buffer do encoder (VBV)

Um keyframe é uma imagem completa, então é bem maior que um frame P. Medido no desktop, com o encoder livre:

| | Keyframe | Frame comum |
|---|---|---|
| Buffer do encoder = 1 segundo (antes) | **~270 KB** | ~7 KB |
| Buffer do encoder = 1 frame (agora) | **~24 KB** | ~16 KB |

O orçamento médio a 10 Mbps e 60 fps é ~20 KB por frame. Um keyframe de 270 KB, a cada segundo, leva dezenas de ms para atravessar o Wi-Fi, e o buffer do celular cresce para absorver isso.

O **VBV** (Video Buffering Verifier, o `-bufsize`) diz quanto um frame pode passar da média. Com 1 frame (como o Sunshine faz), todo frame fica perto de 20 KB. O keyframe sai com menos qualidade, e os frames seguintes refinam a imagem em poucos frames. Configurável em `Capture:Ffmpeg:RateBufferFrames`.

### Sincronia de áudio e vídeo (lip sync)

Quando áudio e vídeo estão no mesmo "stream" (o `a=msid` do SDP), o navegador os mantém sincronizados: o vídeo espera o buffer do áudio, e o áudio é esticado e comprimido para acompanhar o vídeo. No Wi-Fi isso deixava o som irreconhecível, parecendo uma sirene. Como os dois já saem juntos do PC, o cliente coloca cada um num stream diferente (`separateSyncGroups` em `whepClient.ts`): cada um toca com o menor atraso possível.

2. **Decoder:** o chip de vídeo do celular/PC transforma o H.264 de volta em pixels (mediu 0,5 ms).
3. O `<video>` mostra o frame na tela.

### Latência estimada (valores típicos, não medidos ponta a ponta)

| Etapa | Tempo aproximado |
|---|---|
| Captura (espera o próximo frame) | 0–16 ms |
| Codificação na GPU | 2–5 ms |
| Separação dos frames | ~0 ms (antes ~16 ms) |
| Rede local cabeada | 1 ms |
| Jitter buffer + decodificação | ~11 ms |
| Exibição (vsync da tela do cliente) | 0–16 ms |
| **Total** | **~30–65 ms** |

---

## 7. Áudio nos mesmos termos

- **Amostra (sample):** o som é uma onda. O computador mede a altura dessa onda muitas vezes por segundo; cada medida é uma amostra.
- **Taxa de amostragem:** quantas medidas por segundo. Padrão: **48.000 (48 kHz)**.
- **Canais:** 2 em estéreo (esquerdo e direito).
- **PCM:** o áudio cru, só a lista de amostras. É o "BGRA" do áudio.

```
48.000 amostras × 2 canais × 4 bytes = 384 KB/s ≈ 3 Mbps de áudio cru
```

- **Opus:** o codec de áudio do WebRTC. Comprime para ~128 kbps, com perda inaudível.
- **Frame de áudio:** o Opus comprime em blocos de 10 ou 20 ms; cada bloco vira um pacote RTP. O relógio RTP do Opus é 48.000 ticks por segundo.
- **Loopback:** modo do Windows (WASAPI) de "gravar o que está indo para a caixa de som". Quando nada toca, o loopback não entrega nada; por isso os timestamps seguem o relógio e "pulam" depois de um silêncio.
- **Eco (feedback):** se o próprio PC reproduz o stream, o loopback captura esse som de novo, e ele volta no stream, num loop. Acontece só testando no mesmo PC.

No código, o loopback entrega blocos de amostras e o encoder Opus consome blocos de exatamente 10 ms (480 amostras por canal):

```csharp
// server/src/LocalGaming.Server/Capture/Audio/WasapiOpusAudioSource.cs (simplificado)
await foreach (var buffer in recorder.CaptureAsync(cancellationToken))     // PCM float, 48 kHz, estéreo
{
    pending.Append(buffer);                                                 // junta o que chegou
    while (pending.Count >= 480 * 2)                                        // 10 ms × 2 canais
    {
        var bytes = encoder.Encode(pending.Take(960), 480, packet, packet.Length);  // PCM → Opus
        onFrame(new EncodedAudioFrame(packet[..bytes], nextTimestamp, 480));
        nextTimestamp += 480;                                               // relógio RTP do Opus = amostras
    }
}
```
- **Lip sync:** áudio e vídeo têm timestamps próprios; o servidor envia relatórios (RTCP) dizendo quais timestamps são o mesmo instante, e o navegador alinha.

```
loopback (PCM) → encoder Opus → RTP → rede → jitter buffer → decoder → alto-falante
```

---

## 8. Controles nos mesmos termos

- **Polling vs eventos:** a Gamepad API não avisa quando um botão é apertado. Você **pergunta** o estado do controle a cada frame (`navigator.getGamepads()`).
- **Estado:** um retrato do controle num instante: 17 botões (os gatilhos de 0 a 1) e 4 eixos (os analógicos, de -1 a 1).
- **Deadzone:** analógicos nunca param exatamente no zero; esse valor pequeno é tratado como zero.
- **Estado completo em vez de eventos:** mandar "o controle está assim" em vez de "apertou A". Se uma mensagem se perder, a próxima corrige.
- **XInput:** a API do controle de Xbox, que a maioria dos jogos de PC lê.
- **Injeção:** o PC precisa "fingir" que existe um controle plugado. Para o jogo enxergar um controle XInput, é preciso um driver de controle virtual.
- **Contexto seguro:** o navegador só libera a Gamepad API em HTTPS (ou `localhost`).

### Como o controle chega ao jogo

```
controle → (Bluetooth) → celular → Gamepad API → GamepadMessage (JSON) → DataChannel
  → servidor → RemoteGamepads → VIIPER → "controle USB de Xbox 360" → XInput → jogo
```

O cliente lê o controle a cada frame e manda o **estado completo** quando algo muda, e a cada 100 ms mesmo sem mudança (o "heartbeat"):

```ts
// client/src/input/gamepadSender.ts (simplificado)
for (const gamepad of navigator.getGamepads()) {
  let buttons = 0
  for (let i = 0; i < 17; i++) if (gamepad.buttons[i].pressed) buttons |= 1 << i   // bit i = botão i
  send({ type: 'gamepad', index: slot, buttons, leftTrigger: gamepad.buttons[6].value,
         leftX: gamepad.axes[0], leftY: gamepad.axes[1], /* ... */ })
}
```

A mensagem é **neutra** (layout "standard" do navegador, valores de -1 a 1). Quem converte para o formato do Xbox 360 é o servidor, então trocar de driver não muda o cliente:

```csharp
// server/src/LocalGaming.Server/Input/Viiper/ViiperGamepad.cs (simplificado)
Lx = Axis(state.LeftX),      // -1..1 → -32768..32767
Ly = Axis(-state.LeftY),     // navegador: baixo é positivo; XInput: cima é positivo
Lt = Trigger(state.LeftTrigger),  // 0..1 → 0..255
```

- **Bitmask:** um número em que cada bit é um botão. `0x1001` = bit 12 (direcional cima) + bit 0 (A no Xbox).
- **Watchdog (vigia):** se um controle passar 500 ms sem mandar nada (Wi-Fi caiu, aba em segundo plano), o servidor solta todos os botões. Sem isso, o personagem continuaria andando sozinho.
- **Mailbox de 1 item:** o servidor só aplica o estado mais recente; se chegarem dois antes de aplicar, o antigo é descartado. Para estado completo, o mais novo sempre basta.

### HTTPS e certificado

- **Certificado:** um "documento" que o servidor apresenta dizendo "eu sou 192.168.100.100", assinado por alguém. O navegador confia quando quem assina é uma **autoridade certificadora** conhecida.
- **Autoassinado:** o próprio servidor assina o seu certificado. A conexão é criptografada do mesmo jeito, mas o navegador não tem como saber se é mesmo o seu PC, por isso mostra o aviso. Na sua rede, aceitar o aviso é seguro.
- **SAN (Subject Alternative Name):** a lista de nomes e IPs que o certificado cobre. O servidor gera o certificado com `localhost`, o nome do PC e os IPs da rede, e gera outro se o IP mudar.

---

## Glossário

| Termo | Em uma frase |
|---|---|
| Pixel / BGRA | Um ponto da tela / 4 bytes de cor |
| Frame / FPS | Uma imagem / quantas por segundo |
| Codificar / decodificar | Comprimir / descomprimir (aqui) |
| Codec | O formato e as regras (H.264, Opus) |
| Encoder / decoder | Quem executa as regras (`h264_amf`, chip do celular) |
| Bitrate | Orçamento de bits por segundo |
| Keyframe (IDR) | Imagem completa; os outros frames são só diferenças |
| GOP | Distância entre keyframes |
| NAL / Annex B | Pedaços do fluxo H.264 / formato com start code `00 00 01` |
| SPS / PPS | "Manual" que o decoder precisa antes do keyframe |
| Container | Caixa (mp4, mkv) que não usamos em streaming |
| UDP / RTP | Envio sem garantia / formato dos pacotes de mídia |
| SDP / WHEP | Negociação em texto / padrão para trocá-la via HTTP |
| ICE / candidato | Descobrir o caminho de rede / um IP:porta possível |
| DataChannel | Canal de mensagens dentro do WebRTC |
| Jitter buffer | Espera curta para suavizar a chegada irregular |
| PCM / sample rate | Áudio cru / medidas por segundo (48 kHz) |
| Opus | Codec de áudio do WebRTC |
| Loopback | Capturar o que está saindo no alto-falante |
| XInput | API de controle de Xbox que os jogos leem |
