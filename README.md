<p align="center">
  <img src="web/public/favicon.svg" width="72" alt="Tunelo" />
</p>

<h1 align="center">Tunelo</h1>

<p align="center">
  <b>Impressão remota sem computador local: uma arquitetura inter-redes via VPN</b><br/>
  Mande imprimir de qualquer lugar, por API, numa impressora de rede que está em outra cidade,<br/>
  sem computador, Raspberry ou software instalado no local. Só a impressora e um roteador.
</p>

<p align="center">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4" />
  <img alt="React" src="https://img.shields.io/badge/React-19-61DAFB" />
  <img alt="Docker Compose" src="https://img.shields.io/badge/Docker-Compose-2496ED" />
  <img alt="L2TP" src="https://img.shields.io/badge/VPN-L2TP-6cb33f" />
  <img alt="MIT" src="https://img.shields.io/badge/licen%C3%A7a-MIT-lightgrey" />
</p>

<p align="center">
  <img src="docs/img/painel-inicio.png" width="900" alt="Painel do Tunelo: mapa de pontos coloridos por estado" />
</p>

---

## Sumário

- [O problema](#o-problema)
- [A ideia](#a-ideia)
- [Topologia](#topologia)
- [O painel](#o-painel)
- [Como funciona, passo a passo](#como-funciona-passo-a-passo)
- [Componentes](#componentes)
- [Entrega confiável: os problemas difíceis](#entrega-confiável-os-problemas-difíceis)
- [Segurança](#segurança)
- [Instalação rápida](#instalação-rápida)
- [Configurando um ponto (TP-Link Archer C20)](#configurando-um-ponto-tp-link-archer-c20)
- [Mandando imprimir pela API](#mandando-imprimir-pela-api)
- [Desenvolvimento local](#desenvolvimento-local)
- [Limitações conhecidas](#limitações-conhecidas)
- [Estrutura do repositório](#estrutura-do-repositório)

---

## O problema

Empresas com operação distribuída (restaurantes, filiais, depósitos, lojas) precisam
imprimir etiquetas, comandas e documentos **em cada local**, a partir de um sistema central.

A impressora de rede do local tem um IP privado (`192.168.x.x`), atrás do NAT do roteador e,
cada vez mais, atrás do **CGNAT** da operadora. Ou seja: **ninguém de fora consegue alcançá-la**.

As saídas comuns são ruins:

| Abordagem | Problema |
|---|---|
| Computador ligado no local rodando um agente | Custo, energia, atualização, antivírus, suporte e mais um ponto de falha, tudo só para repassar bytes à impressora. Em alguns lugares (ex.: **dentro de uma cozinha**, com calor, gordura e vapor) um computador simplesmente não fica. |
| Serviços de impressão em nuvem | Ou exigem um computador/agente no local, ou só funcionam com **modelos específicos** de um fabricante. |
| Abrir porta no roteador do local | Não funciona atrás de CGNAT e expõe a impressora na internet. |

## A ideia

> **Colocar um computador no local só para receber impressões é usar uma bazuca para matar uma formiga.**

O Tunelo inverte a lógica: cada ponto recebe apenas um **roteador doméstico barato** e dedicado,
que **disca uma VPN para o servidor central** (de dentro para fora, então funciona atrás de
qualquer NAT/CGNAT). O roteador entrega um único IP, o da impressora, e redireciona a porta 9100
do túnel para ela.

O servidor central (uma VPS com Docker) recebe os pedidos por API, sabe qual é o IP fixo de túnel
de cada ponto e fala **direto com a impressora**, pela porta RAW 9100, através da VPN.

Resultado: **qualquer impressora de rede**, em **qualquer lugar com internet**, **sem computador local**.

## Topologia

```mermaid
flowchart TB
    ERP["Sistema de origem<br/>(ERP, WMS, app...)"] -- "HTTPS + token<br/>POST /api/v1/impressoes" --> CADDY

    subgraph VPS["VPS (docker compose)"]
        CADDY["web · Caddy<br/>HTTPS + painel React"]
        API["api · .NET 10<br/>fila, despachante, monitor"]
        DB[("db · PostgreSQL")]
        VPN["vpn · xl2tpd/pppd<br/>L2TP · 10.100.0.1"]
        CADDY -- "/api" --> API
        API --- DB
        API -. "mesmo namespace de rede" .- VPN
    end

    VPN == "túnel L2TP<br/>10.100.0.11" ==> R1
    VPN == "túnel L2TP<br/>10.100.0.12" ==> R2
    VPN == "túnel L2TP<br/>10.100.0.N" ==> RN

    subgraph P1["Ponto 01 (qualquer lugar, atrás de NAT/CGNAT)"]
        NET1["Internet do local<br/>(modem/roteador da operadora)"] -- "porta WAN" --> R1["Roteador Tunelo<br/>DHCP com 1 IP · dst-nat :9100"]
        R1 -- "porta LAN" --> I1["Impressora<br/>192.168.0.100"]
    end
    subgraph P2["Ponto 02"]
        R2["Roteador dedicado"] --> I2["Impressora"]
    end
    subgraph PN["Ponto N"]
        RN["Roteador dedicado"] --> IN["Impressora"]
    end
```

Mesmo diagrama em texto:

```
 [ERP / WMS / app] ──HTTPS + token──▶ ┌────────────── VPS ──────────────┐
                                      │ web (Caddy)  → painel + HTTPS   │
                                      │ api (.NET)   → fila/despachante │
                                      │ db (Postgres)                   │
                                      │ vpn (L2TP)   → 10.100.0.1       │
                                      └───────────────┬─────────────────┘
                                                      │ túneis L2TP (o ponto disca)
                       ┌──────────────────────────────┼─────────────────────────┐
                       ▼                              ▼                         ▼
              Roteador 10.100.0.11           Roteador 10.100.0.12      Roteador 10.100.0.N
              :9100 ─dst-nat─▶ 192.168.0.100  :9100 ─▶ impressora       :9100 ─▶ impressora
                       │
                  [Impressora]
```

**Ligação física em cada ponto:** o roteador do Tunelo **não substitui** a internet do local, ele fica
pendurado atrás dela, como qualquer aparelho da rede:

```
[Internet do local / roteador da operadora] ──(porta WAN)──▶ [Roteador Tunelo] ──(porta LAN)──▶ [Impressora]
```

O túnel L2TP sai pela internet que já existe no local, e a impressora fica sozinha na rede do roteador do Tunelo.

**Decisões que tornam isso simples:**

- **Um ponto = um roteador dedicado = uma impressora.** O DHCP do roteador entrega um único IP (o da impressora).
- **O ponto disca para a VPS**, nunca o contrário: funciona atrás de NAT, NAT duplo e CGNAT, sem abrir porta no local.
- **IP de túnel fixo por ponto** (vem do cadastro). O servidor fala com `IP_do_túnel:9100`, e as redes locais de pontos diferentes podem ser iguais (`192.168.0.0/24` em todos) sem conflito, sem netmap.
- **A VPS não roteia entre túneis** (`ip_forward=0`): um ponto nunca enxerga outro.

## O painel

| Pontos (estado, impressora, ações) | Alarmes |
|---|---|
| <img src="docs/img/painel-pontos.png" alt="Lista de pontos" /> | <img src="docs/img/painel-alarmes.png" alt="Alarmes" /> |

| Configurar roteador (credenciais e passo a passo gerados) |
|---|
| <img src="docs/img/painel-configurar-roteador.png" alt="Configurar roteador" /> |

<sub>Prints com dados fictícios.</sub>

## Como funciona, passo a passo

1. **Cadastro:** o admin cria o ponto no painel. O Tunelo gera usuário, senha e um IP fixo (`10.100.0.x`), grava no `chap-secrets` da VPN e mostra o passo a passo para configurar o roteador.
2. **Conexão:** o roteador do ponto disca L2TP para a VPS. O `pppd` autentica, sobe a interface `pppN` com o IP fixo e o script `ip-up` avisa a API: o ponto fica **online** no painel.
3. **Pedido:** um sistema chama `POST /api/v1/impressoes` com o ponto, o ZPL e as cópias. O trabalho entra na **fila** (PostgreSQL) como `Pendente`.
4. **Despacho:** o despachante pega o trabalho e confere se o túnel do ponto está ativo. Depois consulta o estado da impressora (`~HS`) e abre uma conexão TCP em `10.100.0.x:9100`.
5. **Redirecionamento:** o roteador do ponto encaminha a porta 9100 do túnel para a impressora e a etiqueta sai.
6. **Resultado:** o status vira `Sucesso`, `Falha` ou `Incerto`, e tudo fica registrado nos logs.
7. **Revogação:** o admin revoga o ponto. A credencial sai do `chap-secrets` e o vigia da VPN derruba a sessão ativa na hora.

## Componentes

| Serviço | Tecnologia | Papel |
|---|---|---|
| `vpn` | Debian + `xl2tpd` + `pppd` | Servidor L2TP. IP fixo por ponto via `chap-secrets`, scripts `ip-up`/`ip-down` que avisam a API e um vigia que derruba sessões revogadas. |
| `api` | C# / .NET 10 + EF Core | API REST, fila, **despachante** (paralelo entre pontos, sequencial dentro do ponto), **monitor** (túnel e impressora), geração do `chap-secrets`, auth, logs. Roda no **mesmo namespace de rede da VPN** para enxergar os IPs `10.100.0.x`. |
| `db` | PostgreSQL 16 | Pontos, fila de impressões, eventos (auditoria), tokens, usuários e sessões. |
| `web` | React 19 + Vite, servido pelo Caddy | Painel no estilo das ferramentas de monitoramento de rede (estado por cores, mapa de pontos, alarmes), HTTPS automático e proxy para a API. |

**Telas do painel:**
- **Início:** mapa de pontos coloridos por estado e medidores de sucesso e disponibilidade.
- **Pontos:** cadastrar, configurar o roteador, imprimir teste, **acessar o painel web do roteador remotamente** (ponte pelo túnel, sem VPN no seu PC), revogar e reativar.
- **Alarmes:** pontos com problema e impressões com falha ou incertas.
- **Impressões:** a fila, com reenvio.
- **Logs:** a trilha de auditoria completa.
- **Tokens de API** e **Usuários**.

Estados de um ponto:

| Estado | Cor | Significado |
|---|---|---|
| Online | 🟩 verde | Túnel ativo e impressora respondendo |
| Alerta | 🟨 amarelo | Impressora sem papel, pausada ou com a cabeça aberta |
| Incomum | 🟧 laranja | Túnel ativo, mas a impressora não responde na 9100 |
| Offline | 🟥 vermelho | Túnel VPN desconectado |
| Revogado | 🟦 azul-acinzentado | Credenciais revogadas |

## Entrega confiável: os problemas difíceis

Imprimir pela VPN parece só "abrir um socket na 9100", mas na prática:

| Problema | Como o Tunelo trata |
|---|---|
| **O túnel cai** (link instável, roteador reinicia) | **Detecção em ~20 s** mesmo quando a internet do ponto cai sem aviso: eco LCP a cada 5 s, sessão encerrada após 4 sem resposta (ajustável em `VPN_ECO_INTERVALO`/`VPN_ECO_FALHAS`), e o `ip-down` atualiza o painel na hora. O roteador redisca sozinho. O despachante não tenta enviar com o túnel offline: o trabalho espera **sem gastar tentativa** e sai assim que o túnel volta (o `ip-up` libera a fila na hora). |
| **A porta 9100 não confirma a impressão** | Antes de enviar, consulta o estado com `~HS` (sem papel, pausada, cabeça aberta). Se tiver problema, não envia e tenta de novo depois. |
| **Retentar pode duplicar etiqueta** | A retentativa depende da **fase da falha**. Falhou antes de conectar: retenta com espera exponencial (10s, 30s...) até **3 tentativas** (configurável em `MAX_TENTATIVAS`), depois `Falha`. Caiu **durante** o envio: `Incerto`, sem retentativa automática (o operador confere e reenvia). Além disso, a `idempotencyKey` evita duplicar quando o sistema de origem repete a requisição. |
| **Cópias em várias conexões** | Envia tudo numa conexão só, inserindo `^PQn` no ZPL. |
| **Duas conexões na mesma impressora** | Fila **sequencial por ponto** e paralela entre pontos. O monitor não testa a impressora enquanto há envio em andamento. |
| **MTU/MSS da VPN** (etiqueta com imagem trava) | Interfaces PPP com MTU 1400. Como as conexões até a impressora nascem na própria VPS, o MSS do TCP já sai ajustado, sem depender do roteador do ponto (que geralmente não tem essa opção). |
| **Serviço reinicia no meio de um envio** | Na volta, trabalhos `Processando` viram `Incerto` (não dá para saber se imprimiu). |
| **Envio trava ou dá erro inesperado** (a fila do ponto ficaria presa) | Cada fase tem timeout e há um **teto de 2 min por trabalho**. Erro fora do previsto vira `Incerto` em vez de ficar em `Processando`, e uma **varredura a cada minuto** recupera qualquer trabalho parado há mais de 5 min. A reserva por ponto é sempre liberada (`finally`). |
| **Monitor e envio disputando a impressora** | O monitor **reserva o ponto** antes de testar a impressora: nunca abre uma segunda conexão durante um envio. |

## Acesso remoto aos roteadores (ponte)

Em **Pontos → Acessar roteador**, o Tunelo abre o painel web do roteador do ponto numa aba nova,
**sem instalar VPN no seu computador**, no estilo dos terminais web dos provedores de VPS:

```
Navegador ──▶ VPS:8881 (ponte) ──▶ API (dentro do túnel) ──▶ http://10.100.0.x:PORTA (painel do roteador)
```

- **Link de uso único:** vale por 2 minutos. Ao abrir, vira uma sessão em cookie HttpOnly, que **encerra após 30 min sem uso**.
- **Raiz própria:** a ponte ocupa a raiz de uma porta própria, então o painel do roteador funciona sem reescrever HTML. `Host`, `Origin` e `Referer` são ajustados para o IP do roteador, porque firmwares TP-Link recusam requisições de outro host.
- **Auditoria:** cada acesso fica registrado nos logs (quem abriu, qual ponto e qual porta).
- **Sem domínio, a ponte não tem TLS:** entre o seu navegador e a VPS (porta 8881) o tráfego, inclusive a senha do painel do roteador, vai sem criptografia, e dentro do túnel L2TP puro também. Com domínio, a ponte deve ir para trás do Caddy com HTTPS (evolução planejada).
- **No roteador:** é preciso ativar o **gerenciamento remoto** (no Archer C20: *Sistema → Gerenciamento remoto*, ex.: porta 8888).

## Segurança

- **Primeiro acesso protegido:** a conta de admin é criada pelo navegador, mas exige o **código de instalação** que aparece só no log do servidor (`docker compose logs api`). Ninguém consegue "pegar" o painel antes do dono da VPS.
- **Senhas** com PBKDF2-SHA256 (210 mil iterações). Login e primeiro acesso com **limite de 10 tentativas por minuto por IP**.
- **Tokens de API** por sistema, armazenados só como hash, revogáveis a qualquer momento.
- **Credencial L2TP por ponto**, revogável na hora (a sessão ativa é derrubada).
- **Isolamento:** a VPS não encaminha pacotes entre túneis. O roteador do ponto só expõe a impressora, e só na 9100.
- **Rotas internas** (avisos da VPN para a API) só aceitam chamadas de `127.0.0.1` com segredo, e o Caddy bloqueia `/internal` na borda.
- **HTTPS automático** (Let's Encrypt) quando você usa um domínio.
- **Ponte de acesso aos roteadores (porta 8881) ainda sem TLS:** o acesso passa pelo túnel L2TP até o roteador, mas o trecho navegador → VPS é HTTP puro. Use em redes confiáveis até a ponte ir para trás do Caddy com domínio.

> ⚠️ **L2TP puro não é criptografado.** Ele foi escolhido por ser o que roteadores domésticos baratos (como o Archer C20) oferecem como cliente VPN. A autenticação usa CHAP/MS-CHAPv2 e o conteúdo trafega sem cifra. O conteúdo é a etiqueta. Se ela tiver dados sensíveis, use roteadores com suporte a L2TP/IPsec, WireGuard ou OpenVPN (ver [Limitações conhecidas](#limitações-conhecidas)).

## Instalação rápida

Numa **VPS Linux (KVM) com IP público**, como root, um comando só:

```bash
curl -fsSL https://raw.githubusercontent.com/joaoarebalo/Tunelo/main/install.sh | bash
```

O instalador faz tudo sozinho:
- confere o servidor e instala o Docker, se precisar;
- carrega os módulos PPP do kernel;
- escolhe as portas (usa 8880 se a 80 já tiver Apache/Nginx) e libera no UFW;
- gera o `.env` com segredos aleatórios e sobe os containers.

No final, ele mostra **o endereço do painel e o código de primeiro acesso**.

Com domínio e HTTPS automático:

```bash
curl -fsSL https://raw.githubusercontent.com/joaoarebalo/Tunelo/main/install.sh | DOMAIN=tunelo.seudominio.com bash
```

Rodar o mesmo comando de novo **atualiza** a instalação e mantém os dados. Opções, o que cada etapa
faz, o passo a passo manual, firewall do provedor e solução de problemas estão em
**[docs/INSTALACAO-VPS.md](docs/INSTALACAO-VPS.md)**.

## Configurando um ponto (TP-Link Archer C20)

O painel mostra estes passos já preenchidos para cada ponto, em **Pontos → Configurar roteador**:

1. **Rede → Internet (WAN):** tipo de conexão **L2TP**.
2. **Usuário e senha:** os gerados pelo Tunelo.
3. **Servidor VPN:** o IP ou domínio da sua VPS.
4. **Endereço secundário:** IP dinâmico. **Modo de conexão:** conectar automaticamente.
5. **DHCP:** endereço inicial **igual** ao final (ex.: `192.168.0.100` a `192.168.0.100`), assim só a impressora recebe IP.
6. **Encaminhamento → Servidor virtual:** porta externa **9100**, IP interno `192.168.0.100`, porta interna **9100**, TCP.
7. **Teste:** ligue a impressora no roteador, espere o ponto ficar **Online** e clique em **Imprimir teste**.

> Os nomes dos menus podem variar conforme a versão do firmware. Qualquer roteador com cliente L2TP e servidor virtual (port forward) serve.

## Mandando imprimir pela API

Gere um token em **Tokens de API** e:

```bash
curl -X POST https://SEU_DOMINIO/api/v1/impressoes \
  -H "Authorization: Bearer tun_SEU_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{
    "ponto": "Cozinha Unidade Centro",
    "zpl": "^XA^FO50,50^A0N,40,40^FDOla, Tunelo!^FS^XZ",
    "copias": 2,
    "idempotencyKey": "pedido-123-etiqueta-1"
  }'
```

| Método | Rota | Descrição |
|---|---|---|
| `POST` | `/api/v1/impressoes` | Cria um trabalho (`ponto` pelo nome **ou** `pontoId`, `zpl`, `copias`, `idempotencyKey`). Responde `202` com o `id`. |
| `GET` | `/api/v1/impressoes/{id}` | Status: `Pendente`, `Processando`, `Sucesso`, `Falha` ou `Incerto`. |
| `GET` | `/api/v1/pontos` | Pontos ativos e se estão online. |

> **E se a impressora não for Zebra?** O campo se chama `zpl`, mas o conteúdo é enviado **bruto (RAW)
> na porta 9100**, então qualquer impressora de rede que aceite RAW 9100 recebe (EPL, ESC/POS, PCL...).
> Só duas funções são específicas de Zebra/ZPL:
> - **`^PQ` (cópias):** em outras linguagens, o Tunelo repete o conteúdo.
> - **`~HS` (estado da impressora):** desligue com `HOST_STATUS=false` no `.env`, senão impressoras de
>   outras linguagens podem imprimir o texto "~HS".

## Desenvolvimento local

```bash
# API (precisa de um PostgreSQL rodando)
cd api/src/Tunelo.Api
export ConnectionStrings__Tunelo="Host=localhost;Database=tunelo;Username=postgres;Password=postgres"
export Tunelo__InternalSecret="dev-dev-dev-dev-dev-dev"
export Tunelo__ChapSecretsPath="./dev-data/chap-secrets" Tunelo__SessionsPath="./dev-data/sessions"
dotnet run --urls http://localhost:8080

# Painel (proxy de /api para a 8080)
cd web && npm install && npm run dev   # http://localhost:5173
```

A VPN só funciona no Linux (kernel com PPP). Para testar a impressão sem impressora, rode um
"simulador" que grava o que chega na porta 9100: `nc -lk 9100 > etiquetas.zpl`.

## Limitações conhecidas

- **L2TP sem criptografia** (ver [Segurança](#segurança)). Evoluções naturais: L2TP/IPsec, IKEv2 ou WireGuard para roteadores que suportarem.
- **Confirmação de impressão** depende do `~HS` (impressoras Zebra/ZPL). Outras marcas funcionam, mas sem a checagem de estado.
- **Um único servidor**: sem alta disponibilidade (fora do escopo do TCC).
- **VPS precisa permitir PPP no kernel**: VPS do tipo KVM funcionam. Containers OpenVZ/LXC geralmente não.

## Estrutura do repositório

```
.
├── install.sh              # instalador de um comando
├── docker-compose.yml      # sobe tudo
├── .env.example            # configuração
├── vpn/                    # servidor L2TP (xl2tpd + pppd + scripts)
├── api/                    # backend C# (.NET 10)
│   └── src/Tunelo.Api/
│       ├── Endpoints/      # rotas: pública, admin, auth, interna
│       ├── Services/       # despachante, monitor, impressora, chap-secrets
│       └── Data/           # entidades e DbContext
├── web/                    # painel React + Caddyfile
└── docs/
    └── INSTALACAO-VPS.md   # tutorial completo de instalação
```

---

Projeto desenvolvido como Trabalho de Conclusão de Curso do Bacharelado em Sistemas de Informação
do IFG Câmpus Goiânia, por **João Pedro Arebalo Teixeira**. Licença [MIT](LICENSE).
