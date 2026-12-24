<p align="center"><img src="assets/leveopt-logo.svg" alt="LeveOPT — by boer_eAI" width="720"></p>

# LeveOPT 1.3

Otimizador de Windows 11 focado em jogos, por **boer_eAI**. Ele é reversível, mostra o que mudou e mede o resultado.

> **Uso por sua conta e risco.** O LeveOPT altera serviços, Registro, apps e energia do Windows. Tudo passa por snapshot e pode ser desfeito, mas teste primeiro numa VM ou num PC secundário. Os executáveis não têm assinatura digital.

**Licença:** nenhuma, ou seja, todos os direitos reservados. O código está público para leitura. Copiar, redistribuir ou publicar versões modificadas exige autorização do autor.

Otimizador de Windows 11 focado em desempenho para jogos. Tem um botão **Game Ultra**, que aplica tudo de uma vez, e um **snapshot** que permite desfazer o lote inteiro. O plano completo está em [PLANO-LEVE-1.0.md](PLANO-LEVE-1.0.md).

## v1.3.1: segunda revisão de desempenho

- **RAM para o jogo**: durante a partida, navegadores, launchers e sincronização recebem [prioridade de memória](https://learn.microsoft.com/windows/win32/api/processthreadsapi/ns-processthreadsapi-memory_priority_information) baixa. Se faltar RAM, o Windows tira páginas deles antes de tirar do jogo. Tudo volta quando o jogo fecha.
- **Programas abertos no meio da partida** também são rebaixados, assim que o jogo volta ao primeiro plano. Antes, só contava o que já estava aberto no início.
- **O Leve não gasta CPU atrás do jogo**: a barra de CPU/RAM listava todos os processos a cada 1,5 s, inclusive durante a captura de FPS. Agora ela para quando a janela perde o foco.
- **`> fps` diz o que fazer** conforme o gargalo: placa de vídeo no máximo pede Reflex/Anti-Lag ou limite de FPS; placa sobrando aponta para CPU, RAM ou um limite ligado.
- **`> diagnóstico` mostra se a integridade de memória está rodando** e quanto ela [costuma custar](https://www.tomshardware.com/news/windows-vbs-harms-performance-rtx-4090). Desligar continua sendo escolha sua.

## v1.3: Modo Gaming, latência e diagnóstico

- **Perfil Modo Gaming**: só ajustes de jogo de risco baixo (Modo de Jogo, gravação em segundo plano, janela otimizada, VRR, mouse sem aceleração, teclas de aderência, navegador e launchers em segundo plano, USB e PCI Express sem economia, agente). Não remove apps, não para serviços e não troca o plano de energia.
- **O que pode piorar a latência não vem marcado em nenhum perfil** e o "marcar todos" também não liga: plano Leve Ultimate, reserva de CPU do multimídia em 10% e MPO. São testes A/B, um por vez.
- **Ryzen X3D de dois chips** (7900X3D, 7950X3D, 9900X3D, 9950X3D): o plano Leve Ultimate não aparece mais, porque ele impede o Windows de estacionar o chip sem cache 3D. O diagnóstico oferece voltar ao Equilibrado.
- **`> fps` mede latência**: mostra a latência até a tela, a do mouse até a tela quando houver, e o que limita o FPS (CPU ou placa de vídeo). Se a latência subir além do ruído, o veredito é "piorou", mesmo com mais FPS.
- **`> diagnóstico`** ganhou:
  - quedas em 30 dias (desligamento inesperado, tela azul, erro de hardware, driver de vídeo);
  - SMT/Hyper-Threading desligado na BIOS;
  - Resizable BAR lido pelo gerenciador de dispositivos do Windows, inclusive as janelas acima de 4 GB. Quando não dá para confirmar, o Leve diz "não confirmado";
  - RAM livre e quem mais usa, Secure Boot e TPM 2.0;
  - auditoria do Registro: 14 pontos que outros otimizadores mexem, com botão para voltar ao padrão do Windows (com desfazer).
- **Jogos da Battle.net** (Call of Duty/Warzone, Diablo, Overwatch) agora ativam o Modo Jogo dinâmico.
- **Jogos com anti-cheat de kernel** (Call of Duty, Battlefield, Valorant e outros) não têm mais a prioridade alterada pelo agente; só o que roda em volta deles é rebaixado.
- **Ponto de restauração do Windows** antes de aplicar um perfil. Se o Windows não criar, o Leve avisa e segue com o snapshot próprio.

### O que ficou de fora de propósito

| Ajuste popular | Por que não |
|---|---|
| SystemResponsiveness em 0 | O Windows [só aceita de 10 a 100](https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service) e usa 20 no lugar. |
| "GPU Priority" em Tasks\Games | A mesma página da Microsoft diz que o valor ainda não é usado. |
| NetworkThrottlingIndex, Win32PrioritySeparation, Timer Resolution, fila do mouse | Sem medição conhecida que mostre ganho em jogos. |
| Prioridade alta do jogo pelo Registro (IFEO) | Pode tirar CPU do áudio, do mouse e do anti-cheat. |
| Driver NVMe nativo pelo Registro | A Microsoft [bloqueou o truque](https://www.techpowerup.com/347650/microsoft-removes-registry-hack-for-faster-nvme-ssds-in-windows-11) em março de 2026. |
| Modo Xbox para ganhar FPS | [Economizou cerca de 600 MB de RAM, sem mudar o FPS](https://www.notebookcheck.net/Windows-11-Xbox-mode-uses-less-RAM-vs-stock-Windows-11-but-it-doesn-t-result-in-more-gaming-performance.1322584.0.html). Só vale com pouca RAM. |
| Desligar Secure Boot ou TPM | Call of Duty e Battlefield 6 exigem os dois. |

## v1.2: diagnóstico e etiquetas de impacto

- **Coluna "impacto"** em cada ajuste, mostrando onde o ganho aparece e quão grande costuma ser, com a faixa típica no detalhe. O estado agora aparece como **feito / pendente**.
- **`> diagnóstico`:**
  - monitor abaixo da taxa nativa, com o botão **corrigir**, confirmação manter/voltar e volta automática em 15 s;
  - RAM sem XMP/EXPO e em canal único;
  - sugestão de limite de FPS;
  - driver de vídeo antigo;
  - disco quase cheio.

## Gerar o instalador (para distribuir entre amigos)

1. Instale o Inno Setup 6 (uma vez só):
   ```powershell
   winget install JRSoftware.InnoSetup
   ```
2. (Opcional) Coloque o `PresentMon-2.x.y-x64.exe` em `packaging\tools\` para ele entrar no instalador.
3. Na pasta `leve-next`, rode o script abaixo. Ele testa, publica, gera o Setup e calcula o SHA-256:
   ```powershell
   powershell -ExecutionPolicy Bypass -File packaging\build-installer.ps1 -Version 1.3.1
   ```
4. Saída em `packaging\out\`:
   - `Leve-Setup-1.3.1.exe`;
   - `Leve-Setup-1.3.1.sha256.txt`, para mandar por um canal diferente do instalador.

**O que o instalador faz:**
- instala em `C:\Program Files\Leve`, pasta protegida;
- cria um atalho no Iniciar (o da área de trabalho é opcional);
- instala o .NET Desktop Runtime 10 se faltar (via winget) e, se não conseguir, abre a página de download;
- mostra o LEIA-ME antes de instalar.

**Ao desinstalar:**
- avisa que os ajustes não são desfeitos sozinhos;
- para o agente e remove a tarefa e a entrada de inicialização dele.

## v1.1: Modo Jogo dinâmico

O `Leve.Agent.exe` fica ao lado do `Leve.exe` e liga com o ajuste **"Modo Jogo dinâmico (agente)"** em `> gaming`. O ajuste vem marcado no Ultra e no Dev e tem desfazer.

- **O jogo em primeiro plano** (qualquer exe dentro das bibliotecas da Steam, Epic, Battle.net, Xbox, EA, Ubisoft, GOG ou Riot) vai para prioridade **acima do normal**, exceto os que têm anti-cheat de kernel.
- **Pesados** (navegadores, launchers, OneDrive e Google Drive, VS Code, Obsidian) vão para **abaixo do normal + EcoQoS**.
- **Comunicação e música** (Discord, Teams, Spotify) **ficam intocados**: rebaixá-los com a CPU cheia faria a voz picotar.
- **A troca entre jogos é automática**: se o launcher (REDprelauncher, League Client…) passar o foco para o jogo, o agente muda de alvo.
- **Restauração cuidadosa**: só volta o que ainda está como o agente deixou, então o EcoQoS que o próprio Chrome/Edge aplicam nas abas de fundo é preservado. Se o agente morrer no meio da partida, a próxima execução desfaz o rebaixamento pelo diário `agent-demoted.json`.
- **Quando o jogo fecha, tudo volta** exatamente como estava.
- **Custo em repouso ≈ 0% de CPU.** Não há timer nem polling: o agente só acorda quando a janela em primeiro plano muda ou quando o jogo fecha. Usa cerca de 20 MB de RAM e roda sem administrador.
- **Status na barra do topo:** `agente: em jogo · jogo.exe · 7 rebaixados`.
- **Log** em `%LOCALAPPDATA%\Leve\agent.log`.

### Também na v1.1
- **`> fps` (PresentMon):** captura A (sem otimização) e B (com), com FPS médio, 1% low e um veredito que considera o ruído. A tela é mínima e nada roda sobre o jogo.
  - Temperatura: só a máxima da GPU NVIDIA, lida pelo driver.
  - A captura começa 10 s depois do clique, para dar tempo de voltar ao jogo.
  - Baixe o PresentMon 2.x de console (`PresentMon-2.x.y-x64.exe`) em github.com/GameTechDev/PresentMon/releases e coloque ao lado do `Leve.exe`.
  - O Leve só executa a cópia protegida, com assinatura válida da "Intel Corporation".
- **GPU dedicada por jogo:** só em PC com duas GPUs.
- **Rede sem economia de energia:** um ajuste por placa, no Ultra.
- **MPO desligado:** ajuste manual para teste A/B.

### Publicar (dois executáveis na mesma pasta)
```powershell
dotnet publish src/Leve.App/Leve.App.csproj -c Release -o publish
dotnet publish src/Leve.Agent/Leve.Agent.csproj -c Release -o publish
```

## O que o M3 acrescenta

- **Segurança × desempenho, só se você marcar.** Na confirmação do Game Ultra aparece uma caixa vermelha separada. Nem o perfil nem o "marcar todos" ligam esses itens:
  - **Desligar a integridade de memória (HVCI)**: costuma render 5 a 10% de FPS e pede reinício. Só aparece se o HVCI estiver ligado.
  - **Defender ignora as pastas de jogos**: o Leve encontra Steam (todas as bibliotecas), Epic, Xbox/Game Pass, EA, Ubisoft, GOG e Riot. Nunca aceita a raiz de uma unidade, o Windows, o Program Files inteiro ou um perfil de usuário.
- **Relatório de antes e depois** (`> relatório`): processos, RAM em uso, memória comprometida, serviços rodando e apps na inicialização.
  - A referência "antes" é gravada automaticamente na primeira vez que o Leve abre.
  - Botões para medir de novo, trocar a referência e copiar o texto.
- **Dev Drive** (perfil Dev): atalho para a tela do Windows que cria o volume. O Leve não cria volumes sozinho.

## O que o M2 acrescenta

- **Apps**: 24 apps de fábrica removíveis, entre eles Copilot, Teams, Outlook novo, Clipchamp, Bing e Dicas.
  - A remoção vale só para a sua conta. Desfazer re-registra o app sem internet.
  - Xbox, Store, Terminal, Fotos e codecs nunca entram na lista.
- **Inicialização**: o Leve lê o que abre com o Windows *neste* PC.
  - Launchers, chat e navegadores vêm marcados no Ultra.
  - Sincronização de nuvem (Google Drive, OneDrive) nunca vem marcada.
  - Antivírus, anti-cheat, drivers e periféricos ficam protegidos e nem aparecem.
- **Updaters de terceiros** (Google, Edge, Adobe, Opera, Brave e outros): as tarefas agendadas que acordam em segundo plano são desligadas.
- **Energia**:
  - Plano *Leve Ultimate* (desde a v1.3, só como teste A/B). Na tomada: CPU mínima 100%, sem core parking, USB e PCIe sem economia. Os C-states continuam ligados.
  - Hibernação e Inicialização Rápida desligadas (só em desktop).
- **Serviços parados na hora**: o ganho de RAM aparece sem reiniciar.
- **Limpeza de disco**: tela própria em `> limpeza`, com o tamanho de cada item.
  - Limpa temporários, cache do Windows Update e do Delivery Optimization, despejos de travamento e a Lixeira.
  - Nunca apaga Prefetch nem cache de shaders.
  - Não entra no snapshot, porque apagar arquivo não tem volta.

## O que o M1 entrega

- **35 ajustes** em 5 módulos: privacidade, processos de fundo, serviços, gaming e visual. O catálogo fica em `src/Leve.Core/Catalog.cs`.
- **Perfis**:
  - *Modo Gaming* (v1.3): só ajustes de jogo de risco baixo.
  - *Game Ultra*: tudo marcado, menos os testes A/B; é o padrão ao abrir.
  - *Gamer + Dev*: mantém o indexador, o spooler e o visual.
  - *Manual*: você marca item a item.
- **Aplicar tudo**: o botão `⚡ GAME ULTRA` ou `enter` abre uma confirmação com o resumo real do que vai mudar. O resumo é calculado lendo o estado atual da máquina.
- **Snapshot por lote**:
  - O valor original de cada alvo é gravado **antes** da primeira escrita.
  - Cada escrita é conferida por releitura.
  - `u` desfaz o último lote. "desfazer este ajuste" reverte um item só.
  - Se algum programa alterou um valor depois do Leve, a reversão preserva esse valor e avisa no log.
- **UI terminal**: barra ao vivo de CPU, RAM e número de processos; módulos à esquerda; log de execução embaixo; tudo pelo teclado.

| Tecla | Ação |
|---|---|
| `↑` `↓` | navegar |
| `espaço` | marcar/desmarcar |
| `a` / `x` | marcar/desmarcar visíveis |
| `enter` | aplicar marcados |
| `p` | trocar perfil |
| `/` | filtrar |
| `u` | desfazer último lote |
| `r` | reler estado |
| `?` | ajuda |

## Estrutura

```
src/Leve.Core      modelo, catálogo, motor (apply/revert), snapshots JSON   net10.0 (testável em qualquer SO)
src/Leve.Windows   Registro, SCM, Task Scheduler (COM), métricas, fatos     net10.0-windows (sem PowerShell)
src/Leve.App       WPF, tema terminal, MVVM sem dependências              net10.0-windows
tests/Leve.Core.Tests  xUnit: motor, catálogo, store
```

Os dados ficam em `%LOCALAPPDATA%\Leve\`: snapshots em `snapshots\`, além de `leve.log` e `crash.log`.

## Compilar e gerar o .exe

O build exige o .NET SDK 10. Para rodar o app, o PC precisa do .NET Desktop Runtime 10.

```powershell
dotnet test tests/Leve.Core.Tests
dotnet publish src/Leve.App/Leve.App.csproj -c Release -o publish
```

O resultado é `publish\Leve.exe`, um arquivo único que pede UAC ao abrir.

## Estado desta entrega

- Compila sem erros nem avisos com o SDK 10.0.402, e os testes do Core passam.
- A tela, aplicar, desfazer e corrigir pelo diagnóstico foram conferidos no Wine, um emulador de Windows no Linux.
- **Ainda não rodou num Windows 11 de verdade.** Faltam conferir lá: ponto de restauração, energia de USB e PCI Express, leitura do Resizable BAR, SMT, log de quedas, agente em jogo e captura com o PresentMon.

Antes de usar no PC principal, teste numa VM ou num PC secundário. O snapshot desfaz os ajustes do Leve, mas não substitui um ponto de restauração.
