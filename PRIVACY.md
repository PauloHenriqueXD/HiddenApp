# Política de privacidade / Privacy policy

**Português**

O HiddenApp não coleta, não guarda em servidores e não envia dados pessoais. Não há telemetria, propaganda
nem contas.

- **Configurações, favoritos, macros e a lista de programas bloqueados** ficam só no seu computador,
  em `%AppData%\HiddenApp\`.
- **Verificação de atualizações:** o programa consulta a API pública do GitHub
  (`api.github.com/repos/PauloHenriqueXD/HiddenApp/releases`) e, se você aceitar atualizar, baixa o
  executável do GitHub. Como em qualquer acesso à internet, o GitHub recebe o endereço IP da conexão.
- **Sugestões e doações:** os botões "Sugestões" e "Apoiar" apenas abrem páginas no seu navegador
  (Google Forms, GitHub, GitHub Sponsors). Nada é enviado sem você preencher e confirmar nessas páginas, e
  o que você enviar segue a política de privacidade do respectivo serviço. O formulário vem preenchido
  apenas com a versão do HiddenApp, a versão do Windows e o idioma.
- **Compartilhar macros:** "Compartilhar na comunidade" só abre no navegador um formulário público do GitHub
  preenchido com a macro escolhida (nome, passos — inclusive textos digitados —, modo, repetições e o nome do
  .exe do programa; nunca a pasta do programa, o título da janela ou o agendamento). Nada é enviado sem você
  confirmar no GitHub, e o que for publicado fica visível para qualquer pessoa. A página "Macros da comunidade"
  do site lê essas publicações na API pública do GitHub.
- **Gatilho pelo botão do mouse:** enquanto uma macro com gatilho no mouse está aguardando, o programa monitora
  apenas qual botão foi apertado e em qual janela, para iniciar a macro. Nada é gravado nem enviado,
  e o monitoramento termina quando a macro é parada.
- **Rotas (VPN só no navegador):** os arquivos `.conf` que você importa (eles têm a chave da sua VPN) ficam só em
  `%AppData%\HiddenApp\routes\` e nunca são enviados ao autor do HiddenApp. Quando uma cópia do navegador sai por uma
  rota, o componente wireproxy (código aberto, embutido no programa) conecta direto no servidor da VPN que você
  escolheu; o provedor da VPN vê o seu endereço IP e o tráfego dessa cópia segue a política de privacidade dele.
  "Testar país" consulta `www.cloudflare.com/cdn-cgi/trace` pela rota, só quando você clica. Nada é instalado no
  Windows para isso (sem placa de rede virtual e sem mudar as rotas do sistema).
- **Discord pela rota:** enquanto o Discord estiver aberto pela rota, o HiddenApp liga duas opções do próprio Discord
  (`SKIP_HOST_UPDATE` e `SKIP_MODULE_UPDATE` em `%AppData%\discord\settings.json`) para ele não travar tentando se
  atualizar pelo proxy, e devolve os valores anteriores quando ele fecha (ou no "Desinstalar").
- **Diagnóstico:** "Medir ping" e "Ver caminho" mandam pacotes de ping (ICMP) só para o endereço que você escolher,
  enquanto a medição estiver ligada. A lista de programas vem das conexões abertas do próprio Windows; nada é enviado.
- **O que o programa muda no Windows:** regras do Firewall do Windows (nome `HiddenApp - ...`), filtros de bloqueio na Plataforma de Filtragem
  do Windows (subcamada "HiddenApp"; valem mesmo com o firewall desligado), a pasta
  `HiddenAppClones` na raiz dos discos (cópias bloqueáveis) e, se você ativar, a tarefa agendada
  `HiddenApp`. Tudo pode ser desfeito em **Atualizações ▾ → Desinstalar (remover tudo do computador)**.

**English**

HiddenApp does not collect, store on servers or send personal data. There is no telemetry, advertising or
account. Settings, favorites, macros and the blocked list stay on your computer (`%AppData%\HiddenApp\`).
Update checks query the public GitHub API and, if you accept, download the executable from GitHub (GitHub
sees the connection's IP address). The "Feedback" and "Support" buttons only open pages in your browser
(Google Forms, GitHub, GitHub Sponsors); nothing is sent unless you fill in and submit those pages, and the
form is prefilled only with the HiddenApp version, Windows version and language. "Share with the community"
only opens a public GitHub form prefilled with the chosen macro (name, steps including typed texts, mode, repeats
and the program's .exe name — never its folder, the window title or the schedule); nothing is published unless you
confirm it on GitHub, and what you publish is visible to anyone. Routes: imported `.conf` files (they contain your
VPN key) stay only in `%AppData%\HiddenApp\routes\`; a browser copy using a route connects through the bundled
open-source wireproxy directly to the VPN server you chose (your VPN provider sees your IP), "Test country" queries
`www.cloudflare.com/cdn-cgi/trace` only when clicked, and nothing is installed in Windows for it. Diagnostics only sends
ping (ICMP) packets to the address you pick while measuring. The program changes
Windows Firewall rules (`HiddenApp - ...`), block filters in the Windows Filtering Platform ("HiddenApp" sublayer), the `HiddenAppClones` folder and, if enabled, the `HiddenApp`
scheduled task — all of which can be undone with **Updates ▾ → Uninstall (remove everything)**.
