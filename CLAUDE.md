# CLAUDE.md — contexto do projeto HiddenApp

Guia para assistentes de IA (Claude, Copilot etc.) e para quem chega agora no código.
Leia antes de mudar qualquer coisa. Detalhes de funcionamento estão em [ARQUITETURA.md](ARQUITETURA.md).

## O que é

App **Windows Forms (.NET 9)** com duas abas: **Internet** (corta a internet de programas escolhidos
usando regras do **Firewall do Windows**) e **Macro** (macros que clicam e apertam teclas numa janela, em loop, na hora ou agendadas). Inclui prévia ao vivo da janela, "cópia bloqueável"
(segunda instância de um programa feita de hard links), ícone na bandeja, iniciar com o Windows
e temas escuro/claro. Código e textos-base em **português (Brasil)**; interface traduzida para inglês e chinês simplificado.

## Comandos

```bash
# Compilar (Windows)
dotnet build -c Release

# Gerar o .exe único e autocontido para distribuir (saída em publish\)
dotnet publish -p:PublishProfile=Portatil      # ou: publicar.bat

# Compilar fora do Windows (Linux/macOS) — só para checar erros
dotnet build -c Release -p:EnableWindowsTargeting=true
```

Não há testes automatizados. Validação é manual (ver "Checklist de teste" abaixo).

## Estrutura

| Arquivo | Responsabilidade |
|---|---|
| `Program.cs` | Entrada; instância única (Mutex + EventWaitHandle); argumentos `--tray`, `--updated` e `--restart` (troca de idioma) |
| (abas) | `MainForm` tem a barra de abas (`TabButton`) e alterna entre `_body` (Internet) e `_autoClick` |
| `MainForm.cs` | Janela principal: montagem da UI, listas owner-draw, bandeja, ações |
| `CloneDialog.cs` | Diálogo "Abrir cópia bloqueável" (nova cópia ou existente, nome, argumentos) |
| `ClonesDialog.cs` | Janela "Gerenciar cópias": todas as cópias, abrir/renomear/abrir pasta/apagar, "Apagar as que sobram" |
| `FirewallManager.cs` | Cria/remove regras via `netsh`; guarda a lista de bloqueados |
| `CloneManager.cs` | Cópias numeradas com hard links em `X:\HiddenAppClones\`, metadados (nome/args), abertura e limpeza |
| `WindowEnumerator.cs` | Lista janelas (estilo Alt+Tab), resolve processo/caminho, PIDs por .exe |
| `WindowPreview.cs` | Miniatura ao vivo via DWM Thumbnails |
| `StartupManager.cs` | "Iniciar com o Windows" via Tarefa Agendada (`schtasks /XML`) |
| `AppSettings.cs` | Preferências em `%AppData%\HiddenApp\settings.json` (tema, favoritos, betas, última versão perguntada) |
| `UpdateManager.cs` | `SemVer`; consulta ao GitHub Releases, download, verificação SHA-256 e troca do .exe |
| `UpdateDialog.cs` | Diálogo "Nova versão disponível" com novidades e progresso do download |
| `RoutesPage.cs` | Aba "Rotas": cartão "Sair por outro lugar" (rotas/VPN, abrir navegador pela rota) e "Diagnóstico" (ping ao vivo com `PingGraph`, caminho salto a salto, veredito) |
| `RouteManager.cs` | Rotas (`RouteInfo` em `settings.json`, `.conf` em `%AppData%\HiddenApp\routes`), liga/desliga o wireproxy, argumentos de proxy das cópias (`PrepareLaunch`), teste de país |
| `tools/build-wireproxy.ps1` | Compila o wireproxy (versão em `tools/wireproxy.version`) para `Assets\wireproxy.exe`, embutido pelo csproj se existir |
| `AutoClickPage.cs` | Aba "Macro": caixa de seleção de macros (`_macroList`, owner-draw; favoritas no topo, ordem manual), configuração (alvo, modo, loop, agendamento), passos, prévia clicável; timer que dispara macros agendadas |
| `Macro.cs` | Modelos `Macro`/`MacroStep` (passo = clique em posição relativa 0–1 ou tecla) e `MacroStore` (`macros.json`) |
| `ClickRunner.cs` | Executa macros numa thread: cliques e teclas no modo segundo plano (`PostMessage`) ou real (`SendInput`), loop, segurar, pausas de segurança; acha a janela alvo e captura a posição do mouse |
| `HotkeyDialog.cs` | `HotkeyBox` (grava uma tecla) e diálogo para trocar as teclas de iniciar/parar/capturar |
| `Donation.cs` | Chave Pix de doação; monta o BR Code ("Pix Copia e Cola", com CRC16) e gera o QR (QRCoder); link do GitHub Sponsors |
| `Feedback.cs` | Botão "Sugestões": abre o Google Forms (`GoogleFormTemplate`) ou uma issue do GitHub já preenchidos com versão/Windows/idioma |
| `.github/ISSUE_TEMPLATE/` | Formulários de issue `sugestao.yml`, `problema.yml` e `macro.yml` (macros da comunidade) (ids `versao`, `windows`, `idioma` são preenchidos pela URL) |
| `LICENSE`, `PRIVACY.md`, `CODE_SIGNING_POLICY.md` | Licença MIT e políticas exigidas pela SignPath Foundation (assinatura grátis). Mantenha-as verdadeiras: qualquer acesso novo à rede ou mudança no sistema precisa aparecer na política de privacidade e no "Desinstalar" |
| `docs/` | Site oficial (GitHub Pages): `index.html` (pt-BR), `en/index.html`, `style.css` com as cores do tema escuro. O botão de download aponta para `releases/latest/download/HiddenApp.exe` (sempre a última versão). Recurso novo importante = atualizar o site nos dois idiomas |
| `.github/FUNDING.yml` | Faz o GitHub mostrar o botão "Sponsor" no repositório |
| `SupportDialog.cs` | Janela "Apoiar o projeto": QR, copia e cola, conferência do recebedor e site oficial |
| `I18n.cs` | Traduções: `L.T`/`L.F` (dicionário por texto em português, com modelos `{0}`), `L.Apply(controle)`, `Msg.Show` |
| `Lang/` | `en.json` e `zh-CN.json`: texto em português → tradução (embutidos como `lang.<código>.json`) |
| `Theme.cs` | Paletas, tema atual, escala de DPI (`Theme.S`), barra de título escura, recursos embutidos |
| `ThemedControls.cs` | Controles próprios: `RoundButton` (Primary/Secondary/Danger/Success), `Card`, `ToggleSwitch`, `ThemedListView`, `ThinProgress`, `ThemedToolTip`, renderer do menu |
| `Native.cs` | Todo o P/Invoke (user32, kernel32, dwmapi, iphlpapi, advapi32) |
| `Assets/` | `HiddenApp.ico` (ícone do exe/bandeja) e `logo.png` (cabeçalho), embutidos como recurso |
| `Properties/PublishProfiles/Portatil.pubxml` | Publicação single-file self-contained win-x64 |
| `.github/workflows/release.yml` | Ao enviar tag `v*`: compila no Windows, gera `.exe` + `.sha256` e cria a Release |

## Regras e convenções

- **A UI é montada por código.** Não use o Designer do Visual Studio no `MainForm`/`CloneDialog`
  (ele cria `.resx`/`.Designer.cs` e pode reescrever o arquivo). `MainForm.resx` está no `.gitignore`.
- **Cores sempre de `Theme.Current`** (nunca cores fixas). Controles novos devem ser repintados em
  `MainForm.ApplyTheme()` ou ler a paleta no `OnPaint`. O tema muda em tempo real (`Theme.Changed`).
- **Tamanhos em pixels sempre via `Theme.S(px)`** (escala 125%/150%). Fontes em pontos já escalam sozinhas.
  O app é `SystemAware` de DPI — não trocar para PerMonitor sem revisar `Theme.Dpi`, que é calculado uma vez.
- **Propriedades públicas em controles customizados** precisam de
  `[DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]` — no .NET 9 a ausência
  vira **erro** de build (WFO1000).
- **Saída de `netsh`/`schtasks` é localizada** (vem em português no Windows do usuário). Decida
  apenas pelo **código de saída**, nunca pelo texto.
- **Textos da interface, mensagens e comentários em português.** Nomes de código em inglês.
- **Idiomas (pt-BR, en, zh-CN):** o código continua com o texto em português; a tradução é feita na exibição.
  `L.Apply(form)` no fim do construtor traduz os controles (e continua traduzindo quando o `Text` muda);
  textos desenhados à mão, balões, menus, `MessageBox` (use `Msg.Show`) e notificações passam por `L.T`.
  Textos montados com partes variáveis usam **modelos**: `L.F("Internet bloqueada para {0}.", nome)` — não monte
  frases com `$"..."` + condicionais dentro (o modelo não casa). **Todo texto novo entra em `Lang/en.json` e
  `Lang/zh-CN.json`** com a mesma chave em português (e os mesmos `{0}`). Sem tradução, aparece em português.
  O idioma é escolhido no início (`L.Init`); trocar exige reiniciar (`--restart`).
- **Requer administrador** (`app.manifest` → `requireAdministrator`). Tudo que o app abre por conta
  própria (cópias) deve ser iniciado **sem elevação** via `Native.StartUnelevated`.
- Nullable está ativado; mantenha o build **sem warnings**.
- **Todo botão novo ganha um balão de ajuda** via `_tips.Set(botão, título, explicação)` (`ThemedToolTip`),
  explicando o que ele faz na prática. Verde (`ButtonKind.Success`) = liberar; vermelho (`Danger`) = bloquear.
- A lista de janelas tem 5 colunas: **0 = estrela de favorito**, 1 = janela (ocupa o espaço que sobra,
  ver `FitColumns`), 2 = programa, 3 = PID, 4 = internet. Clique na coluna 0 alterna o favorito
  (`IsStarArea`) e não conta como duplo clique de bloqueio.
- Cartões de destaque usam `Card.Accent`: `Favorite` (borda amarela, `Palette.Favorite`) e `Danger` (vermelha).
- Para exibir programas use `DisplayName(path)` (nome amigável + nome da cópia) e `DrawProgramItem`
  para listas (bloqueados/favoritos), em vez de desenhar à mão.

## Armadilhas conhecidas (não "consertar" sem entender)

- **O firewall bloqueia por caminho do .exe, nunca por PID ou janela.** Duas janelas do mesmo
  programa compartilham o bloqueio. A "cópia bloqueável" existe exatamente para contornar isso.
- **Cópias são hard links:** mesmo conteúdo do original. Nunca escreva em arquivos dentro de
  `HiddenAppClones` achando que é uma cópia independente. Hard links só funcionam no mesmo volume,
  por isso a pasta de cópias fica na raiz do disco do programa original.
- **Um programa pode ter várias cópias** (`Nome_HASH` = cópia 1, `Nome_HASH_2`, `Nome_HASH_3`...). Cada uma
  tem pasta, bloqueio e perfil (`_HiddenAppData`) próprios. Nome e argumentos ficam em `_HiddenApp.json`
  dentro da pasta da cópia; "Abrir" (favoritos) reutiliza esses argumentos — sem eles, navegadores
  repassariam a janela para o original.
- **Reaproveitar cópias:** o `CloneDialog` já vem com a primeira cópia **sem nome, fechada e fora dos favoritos**
  (`CloneManager.FindFree`; "em uso" = algum processo rodando de dentro da pasta, `RunningPaths`/`IsInUse`). Só pré-seleciona
  "Nova cópia" se nenhuma servir. Cópias com nome/favoritas são "identidades" com perfil próprio e não entram nessa escolha.
  `NextNumber` usa o menor número livre. `_HiddenApp.json` agora guarda também `Source` (caminho do original).
- **Cópia desatualizada:** um patch do jogo que troca arquivos (apaga e cria de novo) quebra o hard link: o original fica com o
  arquivo novo e a cópia com o velho (no WYD: set/arma errados na seleção de personagem). `CreateOrUpdate` refaz o link quando
  tamanho/data diferem; `MainForm.LaunchProgram` chama `CloneManager.Refresh` (usa `Source` do `_HiddenApp.json`) antes de **toda** abertura
  de cópia — favoritos, bandeja, bloqueados e `ClonesDialog` —, não só pelo `CloneDialog`. Arquivos que só existem na cópia não são apagados.
- **Gerenciar cópias** (`ClonesDialog`, botão na lista de bloqueados): lista `CloneManager.ListAllClones()` de todos os discos.
  Apagar passa por `MainForm.DeleteCloneEntries`: pula as abertas, tira as regras **antes** de apagar a pasta, devolve o
  bloqueio se a exclusão falhar e remove favoritos/teclas de internet que apontavam para dentro da cópia.
- **Dois bloqueios por .exe:** regra do Firewall do Windows (`netsh`) **e** filtro direto no WFP (`WfpBlocker`, `fwpuclnt.dll`).
  O `netsh` cria a regra (código 0) mesmo com o firewall desligado no perfil da rede atual, e aí nada era bloqueado; o WFP vale com o
  firewall desligado (só depende do serviço BFE). Filtros persistentes numa subcamada própria (`6f1c3e2a-...`), camadas ALE_AUTH_CONNECT
  e ALE_AUTH_RECV_ACCEPT (v4/v6), condição APP_ID + "não é loopback"; chave = MD5 de caminho minúsculo + camada (`KeyFor`), então dá para
  apagar sem o `wfp.json` (lista dos .exe filtrados, em `%AppData%\HiddenApp`). Estruturas x64 (`FWPM_FILTER0` = 200 bytes, offsets
  explícitos) conferidas com o código do WireGuard para Windows — não mexa sem conferir de novo. `FirewallManager.Load` acrescenta o WFP
  em bloqueios antigos; `Unblock`/`RemoveAllRules` apagam os dois (e os filtros de .exe que sumiram da pasta da cópia).
  `MainForm.VerifyBlockAsync` ainda confere 5 s depois se o programa continua com conexão TCP pública; só então lê o estado com
  `FirewallHealth.CheckAsync` (PowerShell, saída JSON de nomes de enum) e explica (firewall desligado, antivírus, política).
- **Bloquear uma cópia bloqueia todos os `.exe` da pasta da cópia** (`FirewallManager.TargetsFor`),
  porque muitos apps usam launcher + outro executável. Ao apagar cópias, as regras precisam ser
  removidas **antes** de apagar a pasta (depois não dá para listar os .exe).
- **Iniciar com o Windows usa Tarefa Agendada**, não a chave `Run` do registro: o Windows ignora
  programas `requireAdministrator` na chave `Run`. A tarefa usa `RunLevel=HighestAvailable` (sem UAC)
  e aponta para o caminho do .exe atual (`RefreshIfEnabled` corrige se ele mudar).
- **Iniciar escondido na bandeja** é feito sobrescrevendo `SetVisibleCore` (campo `_allowShow`).
  Por isso a inicialização fica no construtor do `MainForm`, não no evento `Load` (que só dispara
  quando a janela aparece pela primeira vez).
- **O "X" esconde, não fecha.** Sair de verdade é pelo menu da bandeja (`ExitApp`).
- **Prévia DWM** é desenhada em coordenadas do *Form*, não do painel; por isso `WindowPreview`
  converte o retângulo e atualiza num timer.
- **Derrubar conexões abertas** (`KillTcpConnections`) só funciona para TCP IPv4. Conexões IPv6/UDP
  já abertas podem durar até o programa reconectar; as novas são bloqueadas pela regra.
- **Atualização troca o próprio .exe:** o executável em uso é *renomeado* para `.old` (o Windows não
  deixa sobrescrever) e o novo é copiado no mesmo caminho. A versão nova é aberta com `--updated` e
  **espera o Mutex** da antiga (até 20 s) em vez de sair como "segunda instância". O `.old` é apagado
  depois. O caminho não muda, então a tarefa de inicialização e as regras de firewall continuam válidas.
- **Só o executável publicado se atualiza** (`UpdateManager.CanSelfUpdate`): rodando pelo Visual Studio
  existe um `HiddenApp.dll` ao lado do `.exe`, e o app só oferece abrir a página do GitHub.
- **Uma Release sem `HiddenApp.exe.sha256` não é instalada** automaticamente (por segurança).
- **Limite da API do GitHub** (60/h por IP, sem login): no 403/429 (`RateLimitedException`), `CheckAsync` cai em `CheckWebAsync`,
  que lê o `Location` de `github.com/.../releases/latest` (sem seguir o redirecionamento), monta os links diretos do `.exe`/`.sha256`
  e tira as novidades da seção do `CHANGELOG.md` daquela tag (`raw.githubusercontent.com`). Só versões estáveis nesse caminho.
- **A versão do app vem do `AssemblyInformationalVersion`** (o `<Version>` do csproj, ou o
  `-p:Version` passado pelo workflow a partir da tag). Sufixo `-algo` = beta.
- **Links abertos pelo app** usam `UpdateManager.OpenUrl` (navegador sem privilégio de administrador).
- **Pix de doação:** o código é montado em `Donation.cs` e **nunca** deve vir da internet (um site
  comprometido trocaria a chave). Usar só chave **aleatória** (não CPF/telefone/e-mail). Regras do BR Code:
  nome até 25 caracteres e cidade até 15, sem acentos; o QR é sempre preto no branco. Ao mudar a chave,
  confira o código num app de banco antes de publicar.
- **Auto clique — coordenadas:** pontos são guardados **relativos** à área interna da janela (0–1).
  A thread do clique usa `Native.DpiScope(janela)` para trabalhar na mesma escala de DPI da janela alvo;
  sem isso, cliques erram de lugar em telas com zoom ou em programas sem suporte a DPI.
- **Auto clique — modos:** "segundo plano" usa `PostMessage` no controle filho embaixo do ponto
  (`ChildWindowFromPointEx`); jogos com DirectInput/raw input ignoram (o cursor do jogo até se move, mas o clique
  não vale). "Real" usa `SetCursorPos` + `SendInput` e **só clica com a janela alvo em primeiro plano** (senão pausa)
  — não remova essa proteção.
  O clique real também manda um movimento via `SendInput` (`Native.SendMouseMoveTo`) e segura o botão por `ClickPressMs`:
  jogos leem o mouse por quadro e ignoram clique com apertar/soltar colados (o cursor ia até o ponto e não clicava no WYD).
- **Modos testados e removidos (não funcionaram no WYD):** "segundo plano alternativo" (`SendMessage` + `WM_ACTIVATE`)
  e "real com retorno" (foco temporário). Os valores continuam no enum `ClickMode` só para macros antigas abrirem;
  `MacroStore.Normalize` converte para `SegundoPlano`/`Real`. Não reintroduza sem testar no jogo.
- **Ordem dos modos na interface** é `AutoClickPage.ModeOrder` (índice da lista ≠ valor do enum); ao adicionar um
  modo, inclua nos dois lugares e no `MacroStore.Sanitize`/`Normalize`.
- **Botões só com ícone:** `RoundButton.IconButton(Theme.Glyph.X, "nome", kind)` usa a fonte de ícones do Windows
  (Segoe Fluent Icons / MDL2). O nome vai no balão de ajuda. Cores: verde = criar, vermelho = excluir, ciano = duplicar.
- **Passos de tecla:** `MacroStep.Kind = Tecla` e `Key` = valor de `Keys` (com Ctrl/Alt/Shift). Modo real usa `SendInput`
  com **scan code** (jogos leem o código físico); modificadores são soltos no `finally`. Segundo plano manda
  `WM_KEYDOWN/UP` (ou `WM_SYSKEY*` com Alt) para o controle com foco (`Native.FocusedChild`). As teclas de atalho globais
  (F7/F8/F9) não chegam na caixa de tecla, porque o `RegisterHotKey` as consome.
- **Agendamento:** horário com segundos (`ScheduleTime` = `HH:mm:ss`; macros antigas com `HH:mm` continuam valendo). `AutoClickPage.CheckSchedules` roda a cada 1 s e só dispara até 2 min depois do horário (PC desligado
  ou app fechado no horário = não roda atrasado). `ScheduleLastRun` evita rodar duas vezes no dia; ao mudar o horário, se o
  de hoje já passou, a próxima vez é amanhã. Agendamento nunca vem ligado em macros importadas.
- **Várias macros ao mesmo tempo:** cada execução é um `ClickRunner` próprio em `AutoClickPage._running` (`RunState`).
  **Só uma no modo real** (`RealRun()`): o mouse/teclado e a janela em primeiro plano são um só — duas brigariam. Testes de
  passo também entram na lista (`IsTest`, mesmo `Id` da macro) para respeitar essa regra. F8 para todas; só a macro
  selecionada fica com a edição travada enquanto roda (`CurrentBusy`). Iniciar pela bandeja/agendamento não muda a seleção.
- **Gatilho:** "Iniciar" numa macro com gatilho só a **arma** (`RunState.Armed`, `Runner` null = aguardando). A tecla é uma
  tecla global (`RegisterHotKey`, ids a partir de `AutoClickPage.FirstTriggerId` = 100, registrada pelo `MainForm` via
  `RegisterTrigger`; o `WndProc` repassa para `OnTrigger`). Cada execução é um `ClickRunner` novo no mesmo `RunState`;
  ao terminar, volta a aguardar. Parar (F8, botão, bandeja) **desarma** (`Disarm`). "Uma volta por toque" roda um clone
  com `Loops = 1`. A tecla de gatilho não pode ser atalho do app, gatilho de outra macro armada nem tecla de um passo
  da própria macro (ela se dispararia). O gatilho também é solto enquanto uma tecla está sendo gravada.
- **Gatilho por botão do mouse** (meio e laterais, `Keys.MButton/XButton1/XButton2` em `TriggerKey`): `RegisterHotKey` não
  pega mouse, então usa um gancho global `WH_MOUSE_LL` (`Native.MouseButtonHook`), ligado **só enquanto** alguma macro
  armada usa botão do mouse (`UpdateMouseHook`). O callback precisa ser rápido (dispara `OnTrigger` por `BeginInvoke`),
  engole o clique (e o "soltar" correspondente) e ignora cliques simulados (`LLMHF_INJECTED`), então as próprias macros
  não disparam o gatilho. **Esquerdo/direito** (`IsMainMouseButton`): só em "Uma volta por toque", avisam ao **soltar** (senão
  a macro real arrastaria), **nunca** são engolidos e só contam dentro da janela alvo (`RunState.TargetWindow`, guardada ao
  armar — o gancho não pode procurar janelas); cliques durante uma volta são ignorados.
- **Tecla de internet dos favoritos** (`AppSettings.FavoriteHotkeys`, caminho → `Keys`): tecla global (`RegisterHotKey`, ids a partir de
  `MainForm.FirstFavoriteHotkeyId` = 40000, tratados no `WndProc` **antes** do caso dos gatilhos) que alterna bloquear/liberar.
  É registrada/solta junto com as teclas das macros (`RegisterHotkeys`/`UnregisterHotkeys`, então também fica solta enquanto se grava
  uma tecla). Não pode repetir atalho das macros, gatilho de macro nem tecla de outro favorito; teclas de digitar sem modificador são
  recusadas (seriam engolidas em todos os programas). Passos e gatilhos de macro recusam teclas de favoritos (`FavoriteKeyOwner`).
  Remover o favorito remove a tecla.
- **Iniciar e parar com a mesma tecla:** só uma tecla global é registrada (id de iniciar); no `WndProc`, se algo estiver
  rodando ou armado, ela para tudo.
- **Favoritas e ordem:** a ordem de `_macros` (e do `macros.json`) é a ordem do usuário; a lista mostra `Ordered()`
  (favoritas primeiro) numa `MacroComboBox` owner-draw: o clique na estrela da parte fechada alterna a favorita
  (intercepta `WM_LBUTTONDOWN` no `WndProc` para não abrir a lista); dentro da lista aberta a estrela não é clicável.
  Macro favorita não pode ser excluída (proteção contra exclusão por engano). Subir/descer troca de lugar só dentro do mesmo grupo.
- **Prévia ampliada** (`ZoomPreviewForm`): segunda miniatura DWM da mesma janela alvo, com `AllowUpscale`; `SyncZoom`
  copia alvo, modo de marcar e dica da prévia da aba. Marcadores dos pontos não aparecem sobre a prévia porque a
  miniatura DWM é desenhada por cima de tudo que o app pinta.
- **Passos de texto** (`StepKind.Texto`, `Text`, `PressEnter`, `CharDelayMs`): real = `SendInput` com `KEYEVENTF_UNICODE`
  (`Native.SendChar`, qualquer caractere; jogos que só leem scan code podem ignorar); segundo plano = `WM_CHAR` para o
  controle com foco. Quebra de linha e "Digitar + Enter" mandam a tecla Enter. No modo real, `WaitUntilReady` é conferido a
  cada letra (pausa se a janela sair da frente no meio do texto).
- **Layout da aba Macro:** as configurações ficam num painel com rolagem (`_settingsScroll`) e campos combinados por linha
  (`FlowLayoutPanel`); o editor do passo é uma grade de 4 colunas + linhas inteiras (`_stepNameForm`: Nome, Texto, Posição)
  que aparecem/somem conforme o tipo. Campo novo: prefira linha inteira ou combinar, para não cortar em telas de 1280px.
- **Arquivo `.hiddenmacro`:** JSON `{ Formato: "HiddenApp.Macro", Versao: 3, Macros: [...] }` (2 = passos de tecla, 3 = texto). Ao mudar o formato,
  suba `Versao` e trate versões antigas em `MacroStore.Import` (versões mais novas são recusadas com aviso).
  Ao "segurar", o botão é sempre solto no `finally`, mesmo se a macro for parada.
- **Teclas de atalho globais** usam `RegisterHotKey` no handle do `MainForm` (ids 1–3, tratadas no `WndProc`).
  Se outra aplicação já usa a tecla, o registro falha e o usuário é avisado. Elas são **soltas** enquanto o diálogo de
  teclas está aberto e enquanto a caixa "Tecla" de um passo tem foco (`AutoClickPage.SuspendHotkeys`, por
  `GotFocus`/`LostFocus` — `Leave` não dispara ao trocar de programa); senão o `RegisterHotKey` engole a tecla.
- **Atualização ao ativar a janela** (`Activated`): é adiada com `BeginInvoke` e limitada a cada 3 s. Rodar `RefreshAll`
  durante a restauração de minimizado travava a janela e o Windows ignorava o clique (com aviso sonoro).
- **Balões nos campos:** `ThemedToolTip.Set` também cobre as partes internas de `NumericUpDown`; `SetupTips` copia o
  balão de cada campo para o rótulo dele (pares rótulo/campo dos formulários). Campo novo = balão novo.
- **Sugestões nunca são enviadas pelo próprio app:** só abrimos um formulário no navegador. Não coloque webhook,
  token ou endereço de envio no `.exe` (qualquer um extrai e usa para spam). O link do Google Forms é um modelo
  com as palavras `VERSAO`, `WINDOWS` e `IDIOMA`; se o formulário mudar, gere um novo link pré-preenchido.
  Os ids dos campos nos modelos de issue precisam bater com os parâmetros da URL em `Feedback.OpenGitHub`.
- **Macros da comunidade:** o site é estático; as macros são **Issues** do modelo `.github/ISSUE_TEMPLATE/macro.yml`
  (etiqueta `macro`). A página `docs/macros/` (+ `docs/en/macros/`, script único `docs/macros.js`) lista só as Issues abertas
  com `macro` **e** `aprovada` (o dono aprova pondo a etiqueta), pela API pública sem login (60 consultas/h; cache de 10 min
  no `sessionStorage`). O script lê as seções `### Título` do corpo — **mudar os rótulos do formulário quebra a leitura** (ele
  procura pelo começo: "Nome da macro", "Jogo ou programa", "O que ela faz", "Conteúdo da macro"). Tudo que vem das Issues
  entra com `textContent`, nunca `innerHTML`. No app, "⋯ → Compartilhar na comunidade" usa `MacroStore.ToShareJson`
  (tira caminho completo do .exe, título da janela, agendamento e favorito) e `Feedback.OpenMacroShare` (preenche pela URL;
  se passar de ~7000 caracteres, copia o conteúdo para a pessoa colar).
- **Rotas (VPN só numa cópia do navegador):** o wireproxy (Go, ISC, `THIRD-PARTY-NOTICES.md`) é compilado do código oficial pelo
  workflow (`tools/build-wireproxy.ps1`, precisa de Go) e embutido como recurso `wireproxy.exe` **só se `Assets\wireproxy.exe` existir**
  (está no `.gitignore`; build do VS sem ele compila, e a aba avisa). Na execução é extraído para `%AppData%\HiddenApp\bin`.
  Cada rota = um processo `wireproxy -s -c <id>.wireproxy.conf` (`WGConfig = <id>.conf` + `[Socks5] BindAddress = 127.0.0.1:<porta>`),
  **um por rota** (a mesma chave WireGuard em dois processos derruba a conexão). A rota da cópia fica em `_HiddenApp.json` (`Route`);
  `CloneManager.Launch` chama `RouteManager.PrepareLaunch`, que liga o túnel e acrescenta `--proxy-server=socks5://...`,
  `--host-resolver-rules` (DNS pelo túnel) e `--force-webrtc-ip-handling-policy` (Chromium) ou grava `user.js` no perfil (Firefox).
  Qualquer `.exe` pode ter rota: Chromium/Electron (`IsChromiumLike`: nome conhecido ou `v8_context_snapshot.bin`/`icudtl.dat`+`resources.pak`
  ao lado do .exe) recebem `--proxy-server` (e só navegadores recebem `--host-resolver-rules`); **só os outros** recebem
  `ALL_PROXY`/`HTTP(S)_PROXY` — o atualizador do Discord lê `HTTPS_PROXY`, não aceita SOCKS5 e trava em "Update failed" (o `Native.StartUnelevated` monta o bloco de
  ambiente com `CreateEnvironmentBlock` + extras). Depois de abrir, `MainForm.CheckRouteObeyed` olha as conexões da cópia
  (`RouteManager.CheckConnections`: com o proxy local = obedeceu; direto para IP público = avisa que o programa ignora proxy).
  **Na aba Rotas, só navegadores (`IsBrowser`) abrem como cópia.** Outros programas são abertos **do original** por
  `RouteManager.LaunchDirect` (fechando antes, com confirmação, se já estiverem abertos): Electron instalados pelo Squirrel
  (Discord, Slack...) quebram como cópia ("Cannot find module discord_desktop_core": procuram os módulos na pasta original) e quase
  todos só aceitam uma instância. Esses ficam em `RouteManager.Direct` (.exe → rota, só nesta sessão), contam no `StopUnused`
  enquanto abertos e o `BlockPath` também desliga a rota deles (`DirectRouteOf`).
  **Lançadores Squirrel:** `Discord\Discord.exe` é só um lançador que abre `app-X.Y.Z\Discord.exe` e fecha (argumentos não chegam e o
  HiddenApp achava que o programa tinha fechado, devolvendo o settings e desligando a rota). `ResolveLauncher` troca pelo .exe da `app-*` mais nova.
  **Discord:** o atualizador dele não funciona por proxy ("Update failed — retrying", erro SSL conhecido). `LaunchDirect` liga
  `SKIP_HOST_UPDATE`/`SKIP_MODULE_UPDATE` no `%AppData%\discord\settings.json` (opções do próprio Discord) e guarda os valores originais
  em `%AppData%\HiddenApp\discord-restore.json`; `StopUnused` devolve quando o Discord fecha, `Init` devolve se ficou pendente e o
  "Desinstalar" também. Não usar ferramentas de injeção de DLL (Drover etc.): antivírus/anti-cheat marcam.
  "Conseguir um .conf grátis" abre `account.protonvpn.com/downloads` e vigia `%UserProfile%\Downloads` (*.conf, 15 min) para oferecer importar.
  Arrastar e soltar não funciona (o app é administrador e o Windows bloqueia arrastar do Explorer para ele).
  **Layout:** labels longas da aba usam `AutoSize` + `Anchor` Left|Right dentro de `TableLayoutPanel` com coluna `Percent 100` (`Column()`);
  sem a coluna em 100% o texto quebra a cada duas palavras.
  **Cópia bloqueada nunca usa a rota**, e bloquear uma cópia com rota **desliga a rota** (`BlockPath`): o firewall bloqueia a cópia,
  não o wireproxy. Rotas sem cópia aberta desligam sozinhas (`StopUnused`, a cada 15 s), exceto as ligadas no botão "Ligar".
  `StopAll` ao sair, no "Desinstalar" e no fim do `Program.Main`; `KillOrphans` ao iniciar. "Testar país" usa `cloudflare.com/cdn-cgi/trace`.
- **Diagnóstico:** conexões vêm de `Native.GetTcpConnections` (TCP IPv4 ESTABLISHED, IPs públicos); servidor provável = porta diferente
  de 80/443 e mais conexões. Ping com `System.Net.NetworkInformation.Ping` a cada 1 s (para ao esconder a aba). No caminho, o tempo
  de saltos intermediários é medido com `Stopwatch` (o .NET só preenche `RoundtripTime` quando o status é `Success`).
- **Desinstalar** (`MainForm.Uninstall`): `UnblockAll` **antes** de `DeleteAllClones`, depois `FirewallManager.RemoveAllRules`
  (PowerShell, apaga sobras `HiddenApp - *`) e a tarefa de inicialização. Os dados em `%AppData%\HiddenApp` só são
  apagados no fim do `Program.Main` (`WipeDataOnExit`), quando nada mais salva. Algo novo que o app crie no sistema
  precisa ser desfeito aqui.
- **Visual Studio com arquivos abertos** pode salvar a versão antiga por cima de edições feitas fora
  dele. Ao editar arquivos externamente, recarregue no VS ("Sim para Todos").

## Dados persistidos

| O quê | Onde |
|---|---|
| Programas bloqueados | `%AppData%\HiddenApp\blocked.json` (conferido contra o firewall ao abrir) |
| Preferências (tema, aviso da bandeja) | `%AppData%\HiddenApp\settings.json` |
| Regras de firewall | Nome `HiddenApp - <caminho do exe>`, uma de entrada e uma de saída; filtros WFP persistentes (4 por .exe) na subcamada "HiddenApp", lista em `%AppData%\HiddenApp\wfp.json` |
| Cópias | `X:\HiddenAppClones\<Programa>_<hash8>[_N]\` (+ `_HiddenApp.json` com nome e argumentos) |
| Favoritos | `%AppData%\HiddenApp\settings.json` (`Favorites`, teclas em `FavoriteHotkeys`) |
| Macros | `%AppData%\HiddenApp\macros.json` |
| Teclas de atalho, aba e última macro | `%AppData%\HiddenApp\settings.json` (`HotkeyStart/Stop/Capture`, `LastTab`, `LastMacroId`) |
| Idioma | `%AppData%\HiddenApp\settings.json` (`Language`: `auto`, `pt-BR`, `en`, `zh-CN`) |
| Inicialização | Tarefa agendada `HiddenApp` (argumento `--tray`) |
| Rotas | `settings.json` (`Routes`); `.conf` do usuário em `%AppData%\HiddenApp\routes\<id>.conf`; wireproxy em `%AppData%\HiddenApp\bin`; `discord-restore.json` (só enquanto um Discord aberto pela rota não fechou) |

## Checklist de teste manual

1. Abrir o app (UAC aparece) → lista de janelas com ícones; prévia ao selecionar.
2. Bloquear internet de um navegador → página não carrega; status "BLOQUEADA"; regra aparece em
   "Firewall do Windows com Segurança Avançada". Liberar → volta a funcionar.
3. Abrir cópia bloqueável do Chrome → nova janela sem internet, a original continua com internet.
   Abrir uma segunda cópia (nome "Pessoal", sem bloquear) → as duas cópias têm bloqueio independente.
4. "Gerenciar cópias" → apagar uma cópia fechada e bloqueada → pasta some e regras são removidas; cópia aberta não é apagada.
   Abrir cópia de novo com cópias sem nome fechadas → reaproveita a de menor número (não cria outra).
5. Fechar no "X" → app continua na bandeja; menu da bandeja funciona; "Sair" encerra.
6. Alternar tema escuro/claro → toda a janela, barra de título e menu da bandeja mudam.
7. Ativar "Iniciar com o Windows" → reiniciar/fazer logon → app abre só na bandeja, sem UAC.
8. Abrir o app de novo com ele na bandeja → a janela existente aparece (sem segunda instância).
9. Testar em zoom de tela 125%/150%.
10. Atualização: com um `.exe` publicado de versão menor, "Atualizações → Verificar agora" mostra a
    versão nova; "Depois" mantém o botão "Nova versão" no topo e o item na bandeja; "Atualizar agora"
    baixa, reinicia na versão nova e mantém bloqueios/configurações.
11. Favoritos: estrela da lista de janelas (amarela = favorito, cinza = não; clique alterna) e botão direito; bloquear/liberar/abrir pela lista
    e pelo menu da bandeja; abrir uma cópia favorita reabre com o mesmo perfil.
12. Passar o mouse nos botões → balão de ajuda com as cores do tema.
13. "❤ Apoiar" → QR legível pelo app do banco nos dois temas; "Copiar código Pix" funciona; o banco mostra
    o recebedor "Paulo Henrique Ferrari Mantuaneli".
14. Macro: criar macro, escolher janela, adicionar pontos pela prévia e com F9; "Testar ponto"; iniciar com F7
    com outra janela em foco e parar com F8; modo real pausa ao trocar de janela; trocar as teclas e conferir que
    as novas funcionam; macros continuam salvas após reabrir o app. Passo de tecla (ex.: Ctrl+S no Bloco de Notas) nos
    dois modos; agendar para daqui a 2 minutos (todo dia e só uma vez); favoritar e subir/descer macros. Duas macros em segundo plano
    + uma real ao mesmo tempo (a segunda real deve ser recusada); parar uma pelo cartão "Em execução" e todas com F8.
    Gatilho nos dois modos ("Rodar até parar" e "Uma volta por toque"), com a janela alvo em outro programa em foco;
    mesma tecla para iniciar e parar.
15. Idioma: botão 🌐 → English → reiniciar → janela, balões, menus da bandeja, diálogos e mensagens em inglês;
    repetir com 简体中文 (sem quadradinhos no lugar dos caracteres) e voltar para Português.
16. Rotas: importar um `.conf` do ProtonVPN grátis → "Testar país" mostra o país do servidor; "Abrir navegador" abre uma cópia
    saindo pela rota (site tipo "meu ip" mostra o outro país; o navegador normal mostra o Brasil); fechar a cópia → rota desliga
    sozinha em até 15 s; bloquear a cópia → rota desliga. Diagnóstico: escolher o jogo → ping ao vivo; "Ver caminho" lista os saltos.

## Versão, changelog e lançamento

- Versionamento **SemVer**: `MAIOR.MENOR.CORREÇÃO`, betas com sufixo (`1.2.0-beta.1`).
- A versão fica em `<Version>` no `HiddenApp.csproj`. Ao lançar, atualize **juntos** a versão e o
  [CHANGELOG.md](CHANGELOG.md) (seção `## [X.Y.Z] - AAAA-MM-DD` — o workflow usa ela como texto da Release).
- Para publicar: commit → Actions › "Publicar versão" › Run workflow (digitando `X.Y.Z`), ou
  `git tag vX.Y.Z` + `git push origin vX.Y.Z`. O workflow faz o resto (cria a tag no modo botão).
  Nunca anexe executáveis à mão sem o `.sha256` correspondente.
- Teste de atualização: publique uma beta (`vX.Y.Z-beta.1`), ative "Receber versões beta" num
  executável publicado de versão menor e confira o fluxo completo.
