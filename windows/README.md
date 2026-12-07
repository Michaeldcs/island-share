# Island Share — Windows (v1)

Ilha dinâmica para Windows (clone do NotchPixel, comportamento observado, código próprio)
com compartilhamento estilo Huawei Share via **LocalSend Protocol v2.2** (implementação própria
a partir da documentação pública em https://github.com/localsend/protocol — nada copiado
do LocalSend nem do NotchPixel).

## Stack

- WPF, .NET 8, `net8.0-windows10.0.19041.0`, win-x64
- `src/IslandShare` — app WPF (single-file, self-contained)
- `src/IslandShare.Protocol` — biblioteca `net8.0` agnóstica de plataforma
  (modelos, descoberta, fingerprint, cache, sessões, cliente HTTP)
- `tests/IslandShare.Protocol.Tests` — xUnit, roda em qualquer SO

## Build / publicação (CI — NÃO compila nesta VM Linux)

```powershell
dotnet test IslandShare.sln -c Release
dotnet publish src/IslandShare/IslandShare.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Saída: `src/IslandShare/bin/Release/net8.0-windows10.0.19041.0/win-x64/publish/IslandShare.exe`
(um único .exe; o workflow de exemplo está em `ci/build-windows.yml` — copiar para
`.github/workflows/build-windows.yml` na raiz do repo).

## O que o v1 faz

- Ilha pílula no topo-centro, sempre por cima; hover/clique expande em cartão animado
  (mola); abas: Tocando agora · Prateleira · Área de transferência · Dispositivos ·
  Lembretes · Controles. Temas: escuro, Liquid Glass, acrílico. Modo notch ou flutuante.
  Esconde em tela cheia (ou vira tira fina, configurável).
- Tocando agora via SMTC do Windows (capa, título, artista, play/pause, anterior/próximo,
  progresso). **Sem letra** (fora do v1).
- Volume: rolagem sobre a ilha ajusta o volume (Core Audio); sliders de volume/brilho.
- Área de transferência local (texto, links, imagens, arquivos), fixar itens, clicar restaura.
- Prateleira: arrastar arquivos para a ilha estaciona; arrastar de volta para qualquer
  app/pasta; "Enviar para o celular".
- Chamadas: cronômetro quando um app abre o microfone; `Ctrl+Alt+M` silencia o microfone
  em todos os apps.
- Faixa de jogos: FPS (ETW/DxgKrnl Present) + CPU/GPU/RAM por contadores do Windows.
  **FPS nunca é inventado: se o ETW falhar, mostra "--".**
- Lembretes com popup sobre qualquer janela, inclusive jogos.
- Captura de tela completa (GDI, PNG em `Imagens\Island Share`).
- Gravação de tela via `Windows.Media.AppRecording` — ver "Parcial" abaixo.
- Toast do Windows em transferências; espelhamento de notificações — ver "Parcial".
- Controles rápidos: Wi-Fi/Bluetooth (WinRT Radios), brilho (WMI), modo noturno (tema escuro).

## Compartilhamento (LocalSend v2.2)

- Servidor Kestrel HTTPS embutido na porta **53317**, certificado autoassinado gerado na
  primeira execução e persistido em `%APPDATA%\IslandShare\cert.pem`
  (fingerprint = SHA-256 do certificado).
- Endpoints: `POST /api/localsend/v2/register`, `POST /prepare-upload`,
  `POST /upload?sessionId=…&fileId=…&token=…`, `POST /cancel`,
  `POST /prepare-download`, `GET /download`, `GET /info` (+ página `/` para navegador).
- Descoberta: multicast UDP `224.0.0.167:53317` + varredura HTTP da sub-rede (`/register`).
- Nome do PC: **Acer Nitro**. Pasta de recebimento: `%USERPROFILE%\Downloads\Island Share\`
  (configurável). **Auto-aceitar DESLIGADO por padrão**; primeira vez de um aparelho mostra
  o diálogo Aceitar com a impressão digital; aparelhos confiáveis podem ser marcados para
  auto-aceitar. Ao concluir, a pasta abre sozinha (Huawei Share) e a ilha mostra "Recebido ✓".
- Firewall: tenta criar a regra da porta 53317 via `netsh` com elevação (UAC); se falhar,
  a aba Dispositivos mostra o comando manual. Rede precisa estar como **Privada**.
- Limite honesto do protocolo: **sem retomada** — transferência interrompida recomeça do zero.

## Parcial / não implementado (honesto)

- **Gravação de tela (parcial):** usa `AppRecordingManager` (gravador do Windows/Game Bar).
  Exige a gravação de jogos habilitada no Windows; em PCs sem suporte, a ilha informa
  "gravação indisponível". Captura de tela é completa.
- **Espelhamento de notificações (best-effort):** `UserNotificationListener` exige permissão
  do usuário em Configurações > Sistema > Notificações; sem ela, só os toasts de
  transferência funcionam (esses são completos).
- **FPS:** conta eventos Present do DxgKrnl via ETW; exige sessão ETW (pode pedir elevação)
  e pode subcontar em jogos com vários planos. Se indisponível, mostra "--".
- **Download no navegador:** a página `/` é servida por HTTPS com certificado autoassinado,
  então o navegador mostra aviso de certificado (o protocolo usa HTTP para isso justamente
  porque navegadores rejeitam autoassinado; manter HTTPS na 53317 foi uma escolha de v1).
- **Wi-Fi/Bluetooth:** o toggle via WinRT Radios pode ser recusado sem permissão; nesse caso
  a UI informa para usar as configurações do Windows.
- **Brilho:** via WMI; em monitores externos sem DDC/CI, pode não ter efeito.
- **Fingerprint em HTTPS:** a doc diz que o campo `fingerprint` do corpo é ignorado em modo
  HTTPS; na prática, sem certificado de cliente, o servidor usa o valor do corpo para o
  cache/identidade, e a verificação forte é o cliente conferir o SHA-256 do certificado do
  servidor. Documentado no código.
- **Versão do protocolo:** os exemplos da doc v2.2 usam `"version": "2.0"` (major.minor);
  o app anuncia `"2.0"`, não `"2.2"`.
- Fora do v1 (conforme o spec): OpenUltron, Alt+Tab próprio, barra de tarefas própria,
  papéis de parede ao vivo, gaveta de navegador/stream, PC Deck, mascote.

## Configuração local

`%APPDATA%\IslandShare\settings.json` · `devices.json` · `cert.pem` · `reminders.json` · `clipboard.json`
