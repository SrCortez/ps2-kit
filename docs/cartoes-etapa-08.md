# Cartões de avaliação da Etapa 8 (mais apps no catálogo)

Escritos em 17/12/2026, no formato do registro interno de ferramentas avaliadas do projeto. Respondem às 7 perguntas do desenho
(documento interno do projeto, seção "Cartão de avaliação").

Como foi conferido: API pública do GitHub (`gh api`) para licença, releases, autores dos envios e automação; os três
pacotes da receita foram baixados para uma pasta temporária fora do repositório, conferidos por tamanho e SHA-256 e
**só listados** (nada foi executado) e depois apagados. Nada disto foi testado num PS2.

O Apollo Save Tool (`bucanero/apollo-ps2`) não tem cartão aqui: o mantenedor respondeu "ainda não" em 17/12/2026.

## PS2 Kit: mais apps no catálogo — 2026-12-17

### 🟢 israpps/wLaunchELF_ISR — baixar o `BOOT-EXFAT.ELF` da release `latest`, com versão testada fixada, sem embutir
| Campo | Conteúdo |
|---|---|
| **URL** | https://github.com/israpps/wLaunchELF_ISR · release `latest` ("Latest automated build", 14/01/2026), arquivo `BOOT-EXFAT.ELF`, 356.052 bytes, SHA-256 `2254d5684904d42088421fc6ef6cf46299faa8c85e5764a3789de7108180a6d7` (conferido no arquivo baixado em 17/12/2026, igual ao `digest` do GitHub e ao desenho) |
| **O que é** | Fork do `ps2homebrew/wLaunchELF` (gerenciador de arquivos do PS2) mantido por israpps desde 01/2021; 333 estrelas, último envio em 28/08/2026. Quem mais publicou código: israpps (235), AKuHAK (174), sp193 (100), uyjulian (25). A release `latest` está parada desde 14/01/2026 e traz ~40 `.ELF`, um por combinação de recursos. |
| **Como funciona** | Um `.ELF` solto. A variante `BOOT-EXFAT.ELF` lê pendrive em exFAT, além de FAT32; não carrega o driver de controle de PS3/PS4 (`-DS34`), MMCE nem MX4SIO. |
| **Aplicável?** | Sim: entra no catálogo da aba Apps como app à parte (`APPS\wLaunchELF_ISR`), ao lado do wLaunchELF atual. Não entra no Kit do OPL. |
| **Veredito** | 🟢 **Baixar sob demanda, sem embutir** (2026-12-17). Receita `wlaunchelf-isr` com `ReleaseApi` + versão testada `14/01/2026` fixada. Só a variante exFAT (decisão do desenho). O `saildot4k/wLaunchELF_R3Z` (cartão 🟡 de 15/12) pode substituí-lo depois do teste no PS2. |
| **Motivo** | 1) Licença: **nenhuma declarada** (a API devolve 404 para a licença), igual ao wLaunchELF original que o PS2 Kit já baixa; como só se baixa da fonte, nada é redistribuído; o mantenedor aceitou esse caso para o wLaunchELF atual. 2) Mantido por uma pessoa, com colaboradores antigos do projeto original. 3) Binário montado pela **automação pública** do repositório (`.github/workflows/compile.yml`, ação `marvinpinto/action-automatic-releases`, tag `latest`); a release foi publicada por `github-actions[bot]`. 4) Não traz nada da Sony nem jogo: é um ELF só. 5) A tag `latest` **muda de conteúdo** a cada montagem; por isso a soma testada fica fixa e a pergunta "a versão testada não está mais disponível" já cobre a troca. 6) No PS2 copia, apaga e renomeia arquivos onde a pessoa mandar; não baixa nada; no pendrive deixa só a própria pasta (o que ele grava depois é escolha da pessoa). 7) O catálogo atual não tem gerenciador de arquivos que leia exFAT. |

### 🟢 pcm720/nhddl — baixar `nhddl-v1.2.2.zip` da release fixa, sem embutir; vai junto com o Neutrino
| Campo | Conteúdo |
|---|---|
| **URL** | https://github.com/pcm720/nhddl · release `v1.2.2` (05/04/2026), `nhddl-v1.2.2.zip`, 363.443 bytes, SHA-256 `784469248b1767eb324da4504c704413ea797a8c06af564af2afa50529cacb04` (conferido no arquivo baixado em 17/12/2026, igual ao desenho). Conteúdo listado: `README.md`, `examples/nhddl.yaml`, `nhddl.elf` (367.700 bytes) — só o `nhddl.elf` vai para o pendrive. |
| **O que é** | Tela que lista as ISOs do pendrive (FAT32/exFAT), do HD e do MMCE e abre a escolhida pelo Neutrino. Autor único na prática (pcm720, 357 envios; AKuHAK e reddevild271 com 1 cada), desde 09/2024; 173 estrelas; ativo (envio em 15/12/2026, no ramo `rewrite` da 2.0.0). |
| **Como funciona** | `nhddl.elf` procura o `neutrino.elf` primeiro na própria pasta (o README avisa que o nome pode diferenciar maiúsculas) e depois em `/neutrino/`. Lê `nhddl.yaml` ao lado dele ou em `/nhddl/` e grava em `nhddl\` na raiz do pendrive o cache de títulos, a última escolha e os ajustes por jogo. |
| **Aplicável?** | Sim: app `nhddl` do catálogo, em `APPS\NHDDL`, levando o Neutrino junto (`With`). A pasta `nhddl` da raiz é a sobra (`Leftover`), apagada só com a segunda confirmação. |
| **Veredito** | 🟢 **Baixar sob demanda, fixado na 1.2.2, sem embutir** (2026-12-17). A 1.2.2 é da linha que o autor chama de legada, à espera da 2.0.0: a receita terá de ser refeita quando ela sair. |
| **Motivo** | 1) Licença **AFL-3.0** (API do GitHub): permite baixar e usar; quem só baixa da fonte não tem obrigação além de dar crédito, que a tela Sobre dá. 2) Uma pessoa publica as releases. 3) Há automação (`build.yml`, que publica a `nightly`), mas os arquivos da `v1.2.2` foram **enviados à mão** por pcm720 (13/04/2026 o zip; 23/04/2026 o `.7z` do Neutrino). A soma fixa no programa é a defesa. 4) Não traz nada da Sony nem jogo. 5) Endereço de **versão fixa** (`/download/v1.2.2/`). 6) No PS2 só lê ISOs e grava a pasta `nhddl\` na raiz do pendrive; não baixa nada. 7) É outra forma de abrir jogos (pelo Neutrino), que o catálogo não tinha. Limites: lista só `.iso` inteiro (jogo em partes e ZSO não são citados no README); até 5 pastas de profundidade. |

### 🟢 ps2max32/neutrino — baixar `neutrino_v1.8.0-35-g7b6e14b.7z` da release da NHDDL, sem embutir; só junto com a NHDDL
| Campo | Conteúdo |
|---|---|
| **URL** | https://github.com/ps2max32/neutrino (antigo `rickgaiser/neutrino`, que hoje redireciona) · arquivo anexado à release `v1.2.2` **da NHDDL**: https://github.com/pcm720/nhddl/releases/download/v1.2.2/neutrino_v1.8.0-35-g7b6e14b.7z, 206.797 bytes, SHA-256 `d43289ccf1b89007fbcfb487c1beb355d81638c3efe90c756f1da0efebe6a56e` (conferido no arquivo baixado em 17/12/2026, igual ao desenho). `version.txt` diz `v1.8.0-35-g7b6e14b`. |
| **O que é** | Carregador de jogos do PS2 sem tela (o motor que a NHDDL chama). Autor principal Maximus32/rickgaiser (539 envios), com pcm720, sahlberg, AKuHAK; desde 06/2023; 297 estrelas; ativo (envio em 15/12/2026). |
| **Como funciona** | `neutrino.elf` lê `config/system.toml` a partir da pasta em que foi aberto e carrega os módulos de `modules/`. O pacote, **sem pasta por fora**, traz: `neutrino.elf`, `version.txt`, `README.md`, `config/` (27 `.toml`), `modules/` (38 `.irx` e `ee_core.elf`) e `udpfs_server/` (programa em Python para o PC, 6 arquivos). |
| **Aplicável?** | Sim, como parte (`Kind: Part`) do app NHDDL, na mesma pasta `APPS\NHDDL`. Vão `neutrino.elf`, `version.txt`, todos os `config/*.toml` e todos os `modules/*` (68 arquivos ao todo); ficam de fora `README.md` e `udpfs_server/`. |
| **Veredito** | 🟢 **Baixar sob demanda, fixado no par da NHDDL 1.2.2, sem embutir** (2026-12-17). O Neutrino 1.8.0 "estável" do próprio projeto **não serve** para a NHDDL 1.2.2 (ela pede 1.8.0-13 ou mais novo); usa-se o que o autor da NHDDL anexou e recomenda. Troca de versão só junto com a NHDDL. |
| **Motivo** | 1) Licença **AFL-3.0** (API do GitHub); o crédito vai ao projeto do Neutrino, não ao repositório de onde se baixa. 2) Um autor principal publica as releases do Neutrino; esta cópia foi reenviada por outra pessoa (pcm720). 3) Este `.7z` foi **enviado à mão** por pcm720 à release da NHDDL (é a montagem noturna `-35` do Neutrino, não uma release do próprio projeto); a soma fixa é a defesa, e o conteúdo bate com a receita de montagem do autor no commit `7b6e14b`. 4) Não traz nada da Sony nem jogo: os módulos são os do próprio Neutrino e do ps2sdk (código aberto); nenhuma BIOS. 5) Endereço de versão fixa. 6) No PS2 lê a ISO escolhida e pode emular memory card em arquivo, se configurado; não baixa nada; não deixa pasta própria fora de `APPS\NHDDL`. 7) Abre jogo exFAT e FAT32 pelo pendrive com outro motor que não o do OPL; limite de 64 fragmentos por jogo e ~750 KB/s no USB nos PS2 antigos (README). |
