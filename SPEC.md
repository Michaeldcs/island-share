# Ilha Dinâmica + Compartilhamento estilo Huawei Share — Especificação de construção

> Versão 0.1 — pesquisa e spec. Data: 2026-12-06.
> Máquina-alvo: Acer Nitro V 16, Windows 11, RTX 5060. Celular: Android (o mesmo do Universal Downloader).
> Regra do projeto: construir a partir do comportamento observado, com código próprio. NÃO copiar código proprietário de nenhum dos apps de referência e NÃO copiar o código do LocalSend — implementar o protocolo aberto a partir da documentação pública dele.

## 1. Resumo

O usuário pediu para baixar o app "Not Pixel Dex" (nome ouvido por ditado de voz, não existe com essa grafia) e fazer outro com tudo que tem lá, melhorando a parte de compartilhar arquivos com o celular — com a fluidez do Huawei Share: na Galeria, tocar em Compartilhar e o computador já aparecer; no PC, arrastar para o lado ou clicar no computador; no celular, chega uma notificação. Depois, integrar com o OpenUltron (IA offline) que ele vai instalar no Acer.

Existem DOIS apps reais na Microsoft Store que batem com a descrição. O veredito está na seção 2.

---

## 2. (a) App de referência — veredito e diferenças

### Veredito: o referência mais provável é o **NotchPixel**

Motivo: o usuário pediu explicitamente **"ilha dinâmica bem no centro + compartilhar arquivos com o celular"**. Só o NotchPixel tem as duas coisas juntas. O NotchiDex tem a ilha, mas **não transfere nada para o celular** — a prateleira dele é só local (estaciona o arquivo na ilha e arrasta de volta para o PC).

O fragmento "Dex" no nome ditado ("Not Pixel Dex") aponta para o nome **NotchiDex**, então é possível que ele tenha visto os dois ou misturado os nomes. **Confirmar com ele antes de construir** (ver seção 6, pergunta 1).

### NotchPixel — notchpixel.com

- Microsoft Store ID: `9MXCRL0XBGPH`, publisher **KORE INDUSTRIES**. Na Store desde 29/set/2026. Versão atual 0.5.134 (1/dez/2026).
- Preço: **US$ 9,99 uma vez**, após teste grátis de 7 dias. Sem assinatura, sem conta.
- Windows 10 versão 2004 (build 19041) ou superior e Windows 11, só x64. 21 idiomas.
- Ilha: pílula no **topo-centro** da tela; passar o mouse abre um cartão. Pode virar notch preso na borda ou ilha flutuante, qualquer tamanho, temas (preto, Liquid Glass, Acrylic, suave).
- Recursos verificados (site oficial + Product Hunt + guia de setup):
  - **Tocando agora** de qualquer app que reporta mídia ao Windows (Spotify, YouTube no Chrome/Edge, Apple Music, YouTube Music, VLC, foobar2000), com letra opcional.
  - **Histórico da área de transferência** (texto, links, imagens, arquivos), com itens fixados; fica no PC.
  - **Prateleira de arquivos (file shelf):** arrasta o arquivo para a ilha, ele espera lá; depois arrasta de volta para qualquer app.
  - **Arquivos para o celular:** botão "Send to phone" na prateleira → aparece um QR code → o celular escaneia e baixa pela **mesma Wi-Fi**, sem instalar nada no celular e sem conta. A página é servida pelo próprio NotchPixel, num endereço aleatório com chave aleatória, e só funciona enquanto o código está na tela. Também recebe do celular para o PC (um avaliador comprou "principalmente para mandar arquivos para o celular e do celular para o PC").
  - **PC Deck:** app grátis de celular (Google Play e App Store) que vira trackpad, controle de música e lançador de apps do PC.
  - **Faixa de jogos:** tira de FPS, CPU, GPU e RAM sobre jogos em tela cheia.
  - **Chamadas:** cronômetro de chamada quando um app abre o microfone; `Ctrl+Alt+M` silencia o microfone em todos os apps.
  - **Lembretes** que aparecem até sobre jogos; widgets; controles rápidos; status dos agentes de código (Claude Code/Codex); gaveta de chat de stream; gaveta de navegador.
  - **Pop-ups de volume e brilho**, captura de tela e gravação de tela, Alt+Tab personalizado, barra de tarefas própria e menu Iniciar opcionais, papéis de parede de vídeo ao vivo, widgets de desktop.
  - Condições do envio para o celular: mesma Wi-Fi e rede do Windows marcada como **Privada** (não Pública).
- NÃO tem: mascote/bichinho animado.

### NotchiDex — notchidex.dev

- Microsoft Store ID: `9PCC8P3BJ2W2`. Lançado 4/nov/2026, desenvolvedor solo (Nagesh). App nativo WPF/.NET.
- Preço: **grátis**; Pro **US$ 9,99 uma vez** com teste de 7 dias (verificado no site oficial em 6/dez/2026). Atenção: o Product Hunt (lançamento) e a página da loja ainda mostram **US$ 4,99** — era o preço de lançamento; o preço atual no site oficial é US$ 9,99. Quem instalou antes do Pro paga nada para sempre (Founder).
- Grátis: ilha, tocando agora (com busca), volume rolando o mouse sobre a ilha, bateria, temporizador de foco (5/15/25/50 min), e **Notchi, um gato pixel-art** (acariciar, alimentar, jogar bolinha, sobe de nível).
- Pro: mais 3 bichinhos (Coco, o hamster; Mochi, o golden retriever; Piku, o papagaio), mais expressões, **prateleira de arquivos**, lembretes de água/pausa/descanso dos olhos, cores de pelo e chapéus, tile de Sistema (RAM + apps que mais usam memória), uso de tokens de IA do dia (lê os logs do Claude Code/Codex no PC), área de transferência e alertas (notificações do Windows espiando pela ilha), mover a ilha arrastando e acoplar na borda esquerda/direita.
- Prateleira de arquivos (Pro): "estacione arquivos por um minuto, arraste de volta depois. Nada é copiado ou enviado." — **só local, sem celular.**
- Leve: ~11 MB parado, ~0% de CPU; some em jogos e vídeos em tela cheia; vive só no monitor principal por enquanto. Sem conta, sem telemetria.

### Tabela de diferenças

| | NotchPixel | NotchiDex |
|---|---|---|
| Ilha no topo-centro | Sim (notch ou ilha flutuante) | Sim (arrastável, acopla nas bordas) |
| Tocando agora | Sim, com letra | Sim, com busca |
| Volume/brilho | Pop-ups | Volume rolando sobre a ilha |
| Área de transferência | Sim, com fixados | Sim (Pro; grátis guarda os últimos 10 textos, só em memória) |
| Prateleira de arquivos | Sim | Sim (Pro) |
| **Arquivo PC → celular** | **Sim, QR code, mesma Wi-Fi, sem app no celular** | **Não existe** |
| **Arquivo celular → PC** | **Sim** | **Não existe** |
| Mascote animado | Não | Sim — Notchi, o gato pixel (grátis) + 3 bichos (Pro) |
| Faixa de FPS/CPU/GPU em jogos | Sim | Não (só tile de RAM) |
| Chamada + mudo global | Sim (`Ctrl+Alt+M`) | Não |
| Lembretes | Sim, até sobre jogos | Água/pausa/olhos (Pro) |
| Captura/gravação de tela | Sim | Não |
| Alt+Tab próprio, barra de tarefas | Sim | Não |
| Preço | US$ 9,99 uma vez (7 dias grátis) | Grátis; Pro US$ 9,99 uma vez (7 dias grátis) |
| Peso parado | Não divulgado | ~11 MB, ~0% CPU |

---

## 3. (b) Lista de recursos do clone (referência: NotchPixel)

Só entra o que o NotchPixel comprovadamente tem. Nada inventado, nada copiado do NotchiDex — exceto se o usuário confirmar que o referência é o NotchiDex (ver pergunta 1).

### Ilha (v1)
- Pílula no topo-centro, sempre por cima; passar o mouse (ou clicar) expande em cartão animado; some em tela cheia de jogo/vídeo (ou vira tira fina, configurável).
- Temas: escuro, Liquid Glass, acrílico; tamanho e raio ajustáveis; modo notch preso na borda ou ilha flutuante.
- Abas do cartão: Tocando agora · Prateleira · Área de transferência · Dispositivos (celular) · Lembretes · Controles.
- Animações: expandir/recolher com física de mola, mudança de conteúdo sem trocar de janela; a ilha cresce para mostrar o progresso de uma transferência e encolhe quando termina (igual ao Dynamic Island do iPhone).

### Tocando agora
- Lê a sessão de mídia do Windows (SMTC): Spotify, YouTube no navegador, VLC etc. Mostra capa, título, artista, play/pause, anterior/próximo, barra de progresso. Letra opcional — fora do v1 se exigir serviço externo (letra exige fonte online; decidir na pergunta 7).

### Volume e brilho
- Rolar o mouse sobre a ilha ajusta o volume; pop-up fino de volume/brilho quando muda por tecla.

### Área de transferência
- Histórico local (texto, links, imagens, arquivos), fixar itens, clicar para colar. Tudo fica no PC, nada sai.

### Prateleira de arquivos
- Arrastar qualquer arquivo para a ilha: ele fica estacionado na prateleira. Arrastar de volta para qualquer app ou pasta. Botão "Enviar para o celular" (ver seção 4).

### Chamadas e mudo
- Cronômetro quando um app abre o microfone; atalho `Ctrl+Alt+M` silencia o microfone em todos os apps.

### Faixa de jogos
- Tira fina de FPS, CPU, GPU e RAM sobre jogos em tela cheia (leitura via contadores do Windows).

### Lembretes
- Criar lembrete rápido; aparece sobre qualquer janela, inclusive jogo.

### Captura e gravação
- Captura de tela e gravação de tela a partir da ilha.

### Notificações
- Espelhar notificações do Windows na ilha (permissão do Windows, nada armazenado).

### Controles rápidos
- Wi-Fi, Bluetooth, brilho, volume, modo noturno — atalhos do Windows.

### Fora do v1 (só se o usuário pedir depois)
- Alt+Tab personalizado, barra de tarefas própria, papéis de parede de vídeo, gaveta de navegador/chat de stream, PC Deck (celular como controle remoto do PC), mascote animado (isso é do NotchiDex, não do NotchPixel).

---

## 4. (c) Compartilhamento fluido — desenho (a melhoria que ele pediu)

Meta do usuário: **na Galeria do celular → Compartilhar → o computador já aparece; no PC, arrastar para o lado ou clicar no computador; no celular, chega uma notificação.** Fluidez igual à do Huawei Share.

### Por que o Huawei Share parece instantâneo (observado na documentação oficial)

1. Mesma Wi-Fi, sem conta, sem nuvem, sem pareamento prévio: os aparelhos se descobrem sozinhos na rede local.
2. Um toque só em cada ponta: quem envia escolhe o destino; quem recebe toca em **Aceitar** — e a pasta do arquivo recebido **abre sozinha**.
3. Sem app extra no lado do recebimento para o fluxo básico (no Huawei Share, o PC Manager já vem no PC; no nosso caso, o app da ilha é o "PC Manager").

Fluxos oficiais do Huawei Share, para copiar o comportamento (não o código):

- **Celular → PC:** na Galeria, segurar o arquivo → Compartilhar → tocar no nome do computador → no PC, clicar em **ACEITAR** (ou SALVAR COMO) → a pasta onde o arquivo caiu **abre sozinha** no PC.
- **PC → celular:** (1) botão direito no arquivo → Huawei Share → tocar no nome do celular → no celular, tocar em **ACEITAR**; ou (2) arrastar o arquivo até o nome do aparelho na tela do Huawei Share → **ACEITAR** no celular.
- **Arrastar entre telas (Multi-Screen Collaboration):** com a janela do celular espelhada no PC, arrastar foto/vídeo da janela do celular para a área de trabalho do PC (e vice-versa); área de transferência compartilhada; teclado do PC digita no celular.
- **OneHop (NFC):** encostar o celular no sensor do notebook transfere as fotos/vídeos selecionados (só PNG/JPG/BMP) — depende de hardware NFC no notebook; o Acer **não** tem sensor OneHop, então OneHop fica **fora do escopo**.

### Arquitetura escolhida: protocolo aberto LocalSend (v2.2)

- **NÃO inventar protocolo novo.** Usar o **LocalSend Protocol v2.2** (documentação pública em `github.com/localsend/protocol`, app Apache-2.0, ~101 mil estrelas, versão 1.19.0 de 24/nov/2026). Implementar a partir da documentação do protocolo, com código próprio — não copiar o código do LocalSend.
- Como o protocolo funciona (verificado na documentação):
  - Descoberta: anúncio UDP multicast para `224.0.0.167` na porta `53317`; quem ouve responde com `POST /api/localsend/v2/register` (HTTP/HTTPS). Se o multicast falhar, varredura HTTP dos endereços da sub-rede (mesma rota `register`).
  - Transferência: quem **recebe** levanta o servidor HTTP(S); quem envia manda primeiro só os metadados (`POST /api/localsend/v2/prepare-upload`: nomes, tamanhos, tipos MIME, SHA-256 opcional) e depois os bytes (`POST /api/localsend/v2/upload?sessionId=…&fileId=…&token=…`). Existe também a API reversa de download (para quem não tem o app — "compartilhar por link").
  - Segurança: HTTPS com certificado autoassinado por aparelho; a impressão digital (fingerprint) é o SHA-256 do certificado e serve para reconhecer aparelhos conhecidos e não descobrir a si mesmo.
  - Porta padrão TCP e UDP: `53317`. Firewall do Windows precisa liberar essa porta; rede precisa estar como **Privada** (mesma exigência do NotchPixel).
- Bônus de graça: falando LocalSend v2, o PC também aparece no app oficial LocalSend — o usuário pode usar o LocalSend comum como alternativa sem instalar nada novo. Não é obrigatório, é consequência.

### Componentes

1. **App da ilha (Windows, PC):** a ilha + servidor LocalSend embutido (sempre ligado enquanto a ilha estiver aberta) + pasta de recebimento.
2. **App companheiro (Android, celular):** app próprio, leve, com duas funções: (1) aparecer como destino no **menu Compartilhar do Android** (Share-sheet target); (2) receber arquivos do PC com notificação. Nome de trabalho: "Island Share".

### Fluxo celular → PC (o principal que ele pediu)

1. No celular, na Galeria (ou em qualquer app): selecionar foto/vídeo/arquivo → **Compartilhar** → aparece **"Acer Nitro"** (o nome do PC) direto na lista, sem abrir outro app antes.
   - Para aparecer instantâneo: o companheiro mantém a descoberta aquecida — ao abrir o menu Compartilhar, ele já tem o PC em cache (último visto + impressão digital) e confirma em segundo plano; se o PC estiver na mesma Wi-Fi, aparece na hora. Se o PC não estiver visível (Wi-Fi diferente, PC desligado), o item não aparece — e o app explica o motivo quando aberto.
2. Tocar em **"Acer Nitro"** → o envio começa na hora (sem tela intermediária): barra de progresso na notificação do celular.
3. No PC, a ilha cresce com um cartão de recebimento: miniatura/nome do arquivo, tamanho, progresso, botões **Aceitar** e **Salvar como…**.
   - Primeira vez de um aparelho: exige Aceitar (confiança na primeira vez, com a impressão digital registrada).
   - Depois, se o usuário ligar a opção "aceitar sempre deste celular", os próximos envios entram direto, sem clique — igual ao "quick save" do LocalSend. Padrão: **desligado** (sempre pedir), até ele dizer o contrário.
4. Transferência concluída → **a pasta de recebimento abre sozinha no PC** (comportamento do Huawei Share) e a ilha mostra "Recebido ✓" por alguns segundos, depois encolhe.
5. Pasta padrão: `Downloads\Island Share\` (configurável; "Salvar como…" permite escolher outra pasta na hora).

### Fluxo PC → celular

1. **Arrastar para o celular:** arrastar um arquivo para a ilha → prateleira → arrastar o arquivo da prateleira até o cartão do celular (ou clicar em "Enviar para o celular"): o celular aparece como destino (nome + modelo + ícone).
2. **Clique direto:** botão direito no arquivo no Explorer → "Enviar para o celular (Island Share)" (entrada no menu de contexto) → escolhe o celular.
3. No celular chega uma **notificação**: "Acer Nitro quer enviar 3 arquivos — Aceitar?" → tocar em Aceitar → baixa com progresso na notificação → ao terminar, notificação "Recebido — tocar para abrir" (abre na Galeria/arquivos).
4. Arquivos recebidos no celular vão para `Downloads/Island Share/` (ou a pasta de mídia correspondente: fotos vão para a Galeria via MediaStore).

### Regras de fluidez (o que faz parecer Huawei Share e não "mais um app de envio")

- **Zero cadastro, zero nuvem, zero código QR no dia a dia:** a descoberta é automática na mesma Wi-Fi. (O QR code do NotchPixel existe como alternativa para visitantes sem o app — fica como plano B, não como fluxo principal.)
- **O destino já está lá:** cache de aparelhos conhecidos + anúncio contínuo do PC; o menu Compartilhar não pode depender de uma busca que demora.
- **Um toque por ponta:** enviar = 1 toque no destino; receber = 1 toque em Aceitar (ou zero, com auto-aceitar de aparelho confiável).
- **Feedback imediato nos dois lados:** progresso na ilha (PC) e na notificação (celular) ao mesmo tempo; som/vibração curta ao concluir.
- **A pasta abre sozinha** no recebimento (PC e celular), como no Huawei Share.
- **Falha clara, não silenciosa:** se o PC não aparece, o app diz o motivo em uma frase ("mesma Wi-Fi?", "PC desligado?", "rede Pública?").

### Limites honestos do protocolo (não prometer o que não existe)

- Precisa da **mesma Wi-Fi** (ou o celular como hotspot do PC). Sem internet não é problema — o tráfego é local — mas sem rede local em comum não há descoberta.
- O LocalSend v2.2 **não define retomada** de transferência interrompida: se cair no meio, recomeça do zero. Arquivos grandes em Wi-Fi instável vão sofrer isso; documentar, não esconder.
- Envio é arquivo a arquivo por sessão (sem paralelismo agressivo no protocolo); velocidade = velocidade da Wi-Fi local.
- O PC precisa estar ligado e com a ilha aberta (o servidor LocalSend vive dentro do app da ilha).
- iPhone fica fora do v1 (o companheiro é Android; o protocolo permitiria iOS depois).

---

## 5. (d) Integração com o OpenUltron (fase posterior, depois do v1)

O OpenUltron (assistente de voz offline, guia de instalação em andamento) e a ilha são **dois apps separados que conversam**, não um app só. Pontos de integração, em ordem:

1. **Coexistência visual:** a orbe do OpenUltron continua flutuando (ele a arrasta para onde quiser, inclusive o centro) e a ilha fica no topo-centro. Não fundir as janelas; evitar sobreposição: a ilha reserva o topo, a orbe evita o topo-centro (sugerir canto ou centro da tela, à escolha dele).
2. **Comandos de voz para transferência (via ferramentas do OpenUltron):** "manda essa foto para o PC", "recebe o arquivo do celular", "o que chegou do celular hoje?" — o OpenUltron chama uma ferramenta local (CLI ou HTTP local na porta do app da ilha, só em `127.0.0.1`) que dispara/consulta transferências. A ilha expõe só o necessário: listar aparelhos, enviar arquivo, listar recebidos.
3. **Notificações faladas:** quando um arquivo chega, o OpenUltron anuncia por voz ("Chegou uma foto do seu celular") — a ilha emite um evento local e o OpenUltron fala. Desligável.
4. **Resumo da manhã:** o brief matinal do OpenUltron passa a incluir "3 arquivos recebidos do celular ontem" e espaço livre da pasta de recebimento.
5. **Configuração compartilhada:** nome do PC, aparelhos confiáveis (impressões digitais) e pasta de recebimento são os mesmos nos dois apps — um único arquivo de configuração local, lido pelos dois, para não configurar duas vezes.
6. **Segurança:** nada dessa integração sai do PC (tudo em `127.0.0.1`); a voz nunca envia nome de arquivo para modelo na nuvem sem o usuário permitir — o cérebro local (Ollama) responde os comandos de transferência sem internet.

---

## 6. (e) Perguntas abertas para o usuário

1. **Qual é o app de referência — NotchPixel ou NotchiDex?** O nome ditado ("Not Pixel Dex") mistura os dois. O NotchPixel tem o compartilhamento com o celular; o NotchiDex tem o gatinho pixel. Se for o NotchiDex, o compartilhamento com o celular não existe nele — aí o projeto seria "ilha do NotchiDex + compartilhamento do NotchPixel".
2. **Qual é o modelo do celular e a versão do Android?** (Para o app companheiro e para testar o menu Compartilhar.)
3. **O celular e o PC estão sempre na mesma Wi-Fi em casa?** O compartilhamento exige rede local em comum. Se ele usa dados móveis no celular e Wi-Fi no PC, não funciona — vale confirmar.
4. **Quer o mascote animado (estilo Notchi, o gato)?** Não existe no NotchPixel. Se quiser, entra como extra — um bichinho na ilha — e precisa de arte (pixel-art própria, sem copiar o Notchi).
5. **Receber sem clicar em Aceitar sempre?** Primeira vez sempre pede; depois, prefere (a) pedir sempre ou (b) auto-aceitar do celular dele?
6. **Qual nome o PC deve mostrar no celular?** Sugestão: "Acer Nitro". Pasta de recebimento: `Downloads\Island Share\` está bom?
7. **Letra da música ("tocando agora") entra no v1?** Exige fonte online de letras; sem ela, a aba mostra só capa/controles.
8. **Tecnologia do app da ilha:** nativo WPF/.NET (leve, ~11 MB parado, igual aos dois referências) ou Electron (mais fácil de fazer, mas pesado)? Sugestão: WPF/.NET.

---

## 7. Verificado vs. assumido

**Verificado (fontes na seção 8):**
- NotchPixel: preço, Store ID, publisher, recursos (site oficial, Product Hunt, guia de setup, comparador do próprio autor).
- NotchiDex: preço atual no site oficial (US$ 9,99), recursos grátis vs. Pro, peso, prateleira só local (site oficial aberto e lido).
- Huawei Share: fluxos celular→PC e PC→celular, aceitar, pasta que abre sozinha, OneHop, requisitos (documentação oficial consumer.huawei.com + vídeos de demonstração).
- LocalSend Protocol v2.2: multicast `224.0.0.167:53317`, `POST /api/localsend/v2/register`, `prepare-upload` + `upload`, fingerprint SHA-256, porta 53317 (repositório `localsend/protocol` + artigo técnico).

**Assumido (confirmar com o usuário):**
- Que o referência é o NotchPixel (pergunta 1).
- Que o celular dele é Android (ele usa o app Android do Muse; o Universal Downloader é Android — quase certo, mas confirmar na pergunta 2).
- Que a rede de casa é uma Wi-Fi só para PC e celular (pergunta 3).

**Não verificado:**
- Comportamento real dos apps no PC dele (não há Windows aqui; nada foi instalado nem baixado da Microsoft Store — proibido pela tarefa e impossível neste ambiente).
- Vídeos de demonstração do Huawei Share foram localizados (manuals.plus, 37 s e 88 s), não assistidos frame a frame — os fluxos acima vêm da documentação escrita oficial.

---

## 8. Fontes

- NotchPixel (site oficial): https://notchpixel.com/
- NotchPixel (guia Dynamic Island for Windows): https://notchpixel.com/guides/dynamic-island-for-windows
- NotchPixel (sobre): https://notchpixel.com/about
- NotchPixel (Product Hunt): https://www.producthunt.com/products/notchpixel
- NotchPixel (comparador de apps de notch): https://notchpixel.live/guides/notch-apps-for-windows
- NotchPixel (guia de setup): https://genztech.blog/p/notch-for-windows-11-notchpixel/
- NotchiDex (site oficial + preços): https://notchidex.dev/ e https://notchidex.dev/pricing
- NotchiDex (Product Hunt): https://www.producthunt.com/p/notchidex/notchidex
- NotchiDex Pro: https://shop.notchidex.dev/b/PHWfJ
- Huawei Share (compartilhar entre celular e computador): https://consumer.huawei.com/en/support/content/en-us15894553
- Huawei Share (entre aparelho e computador): https://consumer.huawei.com/ie/support/content/en-gb15819174/
- Huawei Share (arrastar para transferir, OneHop): https://consumer.huawei.com/ph/support/content/en-us15950759/
- Huawei Share (vídeo demo 37 s, arrastar + clipboard): https://manuals.plus/video/4df037c934e271d0653d6e100590190d943a8da2b3d9ebf1b57ce13fd50563ee
- Huawei Share (vídeo 88 s, como usar + gravação de tela): https://manuals.plus/video/89dd392e588cc940f331fd13d2b9e38f27e561dba82fb1b8954e8c218f1b055b
- LocalSend Protocol v2.2: https://github.com/localsend/protocol
- LocalSend (artigo técnico): https://www.devpik.com/open-source/localsend
