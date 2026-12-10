# Projeto: Game Streaming local via navegador

## 1. Visão geral

Criar um sistema próprio de *game streaming* para executar jogos no PC
principal e transmiti-los pela rede local para outros dispositivos da
casa. O usuário acessa uma página pelo navegador da TV, celular ou
notebook, conecta um controle e joga sem precisar instalar um cliente em
cada dispositivo.

O PC continua executando o jogo e fazendo todo o processamento. Os
dispositivos clientes recebem vídeo/áudio e enviam comandos de controle.

**Objetivo principal:** abrir uma URL na rede local, escolher/iniciar um
jogo e jogar na TV ou no celular com um controle.

## 2. Arquitetura conceitual

``` text
                 PC principal (servidor)
        ┌──────────────────────────────────────┐
        │  Jogo (Steam ou outro launcher)      │
        │                 │                    │
        │  Captura de tela/áudio                │
        │                 │                    │
        │  Codificação de vídeo por hardware   │
        │                 │                    │
        │  Servidor .NET + WebRTC              │
        │                 ▲                    │
        │  Recepção e injeção de controles     │
        └─────────────────┬────────────────────┘
                          │
               Rede local (Ethernet/Wi-Fi)
                          │
             ┌────────────┴────────────┐
             │                         │
       Navegador da TV           Navegador do celular
       Vídeo + áudio             Vídeo + áudio
       Controle                  Controle Bluetooth
```

O servidor captura a imagem e o áudio do jogo, codifica o vídeo
(preferencialmente usando o encoder de hardware da GPU) e transmite os
dados. O cliente decodifica e exibe o conteúdo. Os comandos do controle
fazem o caminho inverso.

## 3. Tecnologias candidatas

  -----------------------------------------------------------------------
  Área                                Tecnologia / opção
  ----------------------------------- -----------------------------------
  Backend e gerenciamento             C# / .NET

  Cliente web                         React + TypeScript

  Captura no Windows                  Windows Graphics Capture

  Codificação de vídeo                H.264 inicialmente; HEVC como opção
                                      posterior

  Encoder                             NVENC (NVIDIA), AMF (AMD) ou Intel
                                      Quick Sync, conforme o hardware

  Transporte de vídeo/áudio           WebRTC

  Comandos em tempo real              WebRTC DataChannel ou canal de
                                      controle equivalente

  Controles no navegador              Gamepad API

  Entrada no Windows                  API de entrada / emulação de
                                      controle compatível com XInput

  Áudio                               Captura no servidor e transmissão
                                      via WebRTC
  -----------------------------------------------------------------------

A escolha definitiva das bibliotecas e APIs deve considerar o hardware e
o sistema operacional do PC. A primeira implementação pode ser limitada
ao Windows.

### Por que WebRTC?

WebRTC é uma boa opção para comunicação em tempo real porque já oferece
mecanismos de transporte de áudio/vídeo, adaptação à rede e canais de
dados. Evita construir do zero boa parte da infraestrutura de streaming.

Não é recomendável enviar cada frame como JPEG/PNG por WebSocket: isso
tende a consumir muita banda e gerar uma experiência menos eficiente. O
ideal é transmitir um fluxo de vídeo comprimido, como H.264, usando
codificação acelerada por hardware.

## 4. Navegador como cliente principal

A principal vantagem do navegador é reduzir a necessidade de manter
aplicativos separados para cada plataforma.

Um único cliente React/TypeScript poderia atender, dentro dos limites de
compatibilidade: - Android e iOS; - computadores Windows, Linux e
macOS; - Smart TVs com navegadores compatíveis.

O navegador não é universal em termos de recursos. O suporte a WebRTC,
codecs, Gamepad API, Bluetooth e decodificação acelerada varia por
sistema, fabricante e versão. Smart TVs são o principal ponto de
atenção: alguns navegadores embarcados têm suporte limitado a APIs
modernas.

O cliente web deve ser a primeira opção. Aplicativos nativos só devem
ser considerados se testes reais mostrarem limitações que impeçam uma
boa experiência.

### Possível estratégia híbrida

-   **Cliente principal:** aplicação web acessada por URL na rede local.
-   **Clientes nativos opcionais:** desenvolvidos posteriormente para
    dispositivos em que o navegador tenha limitações.
-   **Servidor e protocolo compartilhados:** todos os clientes usam a
    mesma infraestrutura no PC, sem duplicar a lógica de streaming e
    gerenciamento.

Isso permite adicionar um aplicativo Android/TV no futuro sem reescrever
o backend.

## 5. Componentes do sistema

1.  **Captura:** obter frames da tela ou janela/sessão do jogo e
    capturar áudio.
2.  **Codificação:** comprimir vídeo usando H.264 e, quando possível,
    encoder de hardware.
3.  **Streaming:** transmitir áudio/vídeo ao cliente com baixa latência.
4.  **Input remoto:** receber botões, analógicos, teclado e mouse;
    encaminhar ou converter os eventos para entradas que o jogo
    reconheça.
5.  **Gerenciamento de jogos:** listar jogos, iniciar e encerrar
    processos ou integrar-se à Steam.
6.  **Cliente:** interface para conectar ao servidor, exibir o stream e
    enviar controles.
7.  **Configuração e segurança:** pareamento dos dispositivos,
    autenticação na rede local e controle de sessões.

## 6. Roadmap incremental

### Etapa 1 --- Prova de conceito de vídeo

-   Criar um servidor básico no PC.
-   Capturar a tela.
-   Codificar em H.264.
-   Transmitir via WebRTC.
-   Criar uma página React que receba e exiba o vídeo.
-   Testar primeiro em Chrome/Edge no computador e no celular.

**Critério de sucesso:** abrir uma URL local e visualizar o desktop com
fluidez aceitável.

### Etapa 2 --- Áudio e controles

-   Capturar e transmitir áudio.
-   Ler controles conectados ao dispositivo cliente usando a Gamepad
    API.
-   Enviar eventos ao servidor.
-   Implementar a injeção de comandos no Windows.
-   Testar botões, analógicos, gatilhos e dead zones.

**Critério de sucesso:** controlar uma aplicação no PC a partir do
celular ou de outro dispositivo.

### Etapa 3 --- Integração com jogos

-   Criar uma biblioteca simples de jogos.
-   Permitir iniciar e encerrar jogos remotamente.
-   Investigar integração com a Steam e seus atalhos/protocolos locais.
-   Lidar com resolução, foco da janela e mudanças de tela.

**Critério de sucesso:** escolher um jogo na página e começar a jogar
remotamente.

### Etapa 4 --- Qualidade e experiência

-   Configurar resolução, FPS e bitrate.
-   Ajustar qualidade dinamicamente conforme a rede.
-   Medir latência ponta a ponta.
-   Melhorar reconexão e tratamento de falhas.
-   Adaptar a interface para telas grandes e controles.
-   Testar em uma Smart TV real.

### Etapa 5 --- Clientes nativos, se necessário

-   Avaliar os limites do navegador em cada dispositivo.
-   Criar clientes nativos apenas para plataformas que precisem de
    melhor integração, decodificação, controles ou estabilidade.
-   Reutilizar o protocolo e o servidor existentes.

## 7. Organização inicial do repositório

Uma possível estrutura, sujeita a ajustes durante a implementação:

``` text
GameStreaming/
├── Server/
│   ├── Api/
│   ├── Streaming/
│   ├── Capture/
│   ├── Encoding/
│   ├── Input/
│   └── GameManagement/
├── Client-Web/
│   ├── React
│   ├── TypeScript
│   ├── WebRTC
│   └── Gamepad
└── Shared/
    └── Protocol/
```

A separação é conceitual. Não é necessário criar todos os projetos e
módulos no primeiro dia. Começar com uma prova de conceito pequena reduz
o risco.

## 8. Contrato de comunicação independente do cliente

O servidor não deve depender de saber se o comando veio de um navegador
Android, de uma TV ou de um aplicativo nativo. Definir
mensagens/contratos compartilhados permite trocar ou adicionar clientes
sem reescrever o servidor.

Exemplo ilustrativo de evento de controle:

``` json
{
  "type": "gamepad",
  "button": "A",
  "pressed": true
}
```

O contrato real precisará contemplar também: - estado dos eixos
analógicos; - gatilhos; - identificação do controle; -
desconexão/reconexão; - teclado e mouse, se desejados; - timestamps ou
sequência de eventos, quando necessário.

O formato acima é apenas ilustrativo, não uma especificação final.

## 9. Projetos existentes para estudar

Antes de implementar captura, codificação e protocolo do zero, estudar
soluções existentes pode economizar bastante trabalho:

-   **Sunshine:** servidor open source de game streaming.\
    https://github.com/LizardByte/Sunshine
-   **Moonlight:** cliente de streaming compatível com Sunshine, com
    aplicativos para diversas plataformas.\
    https://moonlight-stream.org/
-   **Steam Remote Play / Steam Link:** solução da Valve para transmitir
    jogos do PC para outros dispositivos.\
    https://store.steampowered.com/remoteplay/

Esses projetos são referências técnicas e também ajudam a avaliar se
vale a pena reaproveitar uma infraestrutura existente. O Moonlight não é
simplesmente uma página web: seu protocolo e seus requisitos de
transporte não se traduzem diretamente em um cliente de navegador comum.

Uma alternativa de escopo é desenvolver primeiro uma interface web
própria e investigar se é possível integrá-la a um servidor existente.
Isso pode reduzir bastante o trabalho de captura e codificação.

## 10. Principais riscos e desafios

-   **Latência:** cada etapa --- captura, codificação, rede,
    decodificação e exibição --- adiciona atraso. É necessário medir a
    latência ponta a ponta.
-   **Rede Wi-Fi:** interferência, sinal fraco e congestionamento podem
    causar stutter e aumento de latência. Ethernet no PC e, se possível,
    na TV tende a ajudar.
-   **Compatibilidade de navegador:** testar WebRTC, codecs, áudio e
    Gamepad API nos dispositivos reais.
-   **Entrada de controle no Windows:** receber os eventos no navegador
    é apenas parte do trabalho; o servidor precisa convertê-los em
    entradas que os jogos reconheçam. Soluções de emulação de controle
    podem exigir drivers e permissões.
-   **Captura e encoder:** disponibilidade e desempenho variam conforme
    GPU, driver e API.
-   **Segurança:** mesmo em rede local, não deixar qualquer dispositivo
    iniciar jogos ou injetar comandos sem autorização. Implementar
    pareamento/autenticação e evitar expor o serviço à internet por
    padrão.
-   **Gerenciamento de sessão:** resolução, foco, troca de usuário,
    bloqueio de tela, permissões e execução de jogos podem exigir
    tratamento específico no Windows.

## 11. Escopo recomendado para começar

Não tentar construir um substituto completo do Moonlight logo de início.
O primeiro objetivo deve ser muito menor:

> Rodar um servidor no PC Windows, abrir uma página no navegador de
> outro dispositivo da rede local e visualizar o desktop via streaming
> de baixa latência.

Depois, adicionar nesta ordem: 1. áudio; 2. controle remoto; 3. execução
de jogos; 4. ajustes de qualidade e estabilidade; 5. compatibilidade com
Smart TVs; 6. clientes nativos somente se forem necessários.

## 12. Decisões ainda em aberto

Antes de implementar, confirmar: - GPU do PC (NVIDIA, AMD ou Intel) e
modelo; - versão do Windows; - resolução e FPS desejados (por exemplo,
1080p/60 FPS como primeiro alvo); - se o PC e a TV estarão conectados
por Ethernet ou Wi-Fi; - modelos/sistemas da Smart TV e do celular; - se
o primeiro protótipo precisa de áudio e controle ou pode começar apenas
com vídeo.

## Resumo

A proposta é um sistema privado de game streaming na rede local. O PC
executa os jogos e atua como servidor; os demais dispositivos acessam um
cliente web, recebem áudio/vídeo e enviam comandos. A estratégia
recomendada é priorizar React + TypeScript no navegador, .NET no
servidor e WebRTC para comunicação em tempo real. O projeto deve evoluir
em etapas, começando pela transmissão do desktop e só depois
incorporando controles e integração com a Steam.
