# Instalando o Tunelo numa VPS

## ⚡ Instalação em um comando

Numa VPS Linux (KVM, Ubuntu/Debian) com IP público, entre como **root** e rode:

```bash
curl -fsSL https://raw.githubusercontent.com/joaoarebalo/Tunelo/main/install.sh | bash
```

Ao final, ele mostra o endereço do painel e o **código de primeiro acesso**:

```
  ✔ Tunelo instalado!

    Painel ............ http://203.0.113.10:8880
    Código de acesso .. K7PQ-2MXN-8RTA  (use na tela de Primeiro acesso)
    Servidor VPN ...... 203.0.113.10  (L2TP, porta 1701/UDP)
    Pasta ............. /opt/Tunelo
```

### Configurações opcionais

Coloque as variáveis **antes do `bash`**. Tudo é opcional: o que não for informado é detectado sozinho.

```bash
# com domínio (HTTPS automático via Let's Encrypt)
curl -fsSL https://raw.githubusercontent.com/joaoarebalo/Tunelo/main/install.sh | DOMAIN=tunelo.seudominio.com bash

# escolhendo a porta do painel
curl -fsSL https://raw.githubusercontent.com/joaoarebalo/Tunelo/main/install.sh | HTTP_PORT=9000 HTTPS_PORT=9443 bash
```

| Variável | Padrão | Para quê |
|---|---|---|
| `DOMAIN` | vazio (acesso por IP) | Domínio do painel. Com ele, o Caddy emite o certificado HTTPS sozinho (precisa das portas 80/443 livres) |
| `PUBLIC_HOST` | IP público detectado | Endereço que os roteadores vão discar (IP ou domínio) |
| `HTTP_PORT` | `80`, ou `8880` se a 80 estiver ocupada | Porta do painel |
| `HTTPS_PORT` | `443`, ou `8443` se a 443 estiver ocupada | Porta HTTPS |
| `ROUTER_PROXY_PORT` | `8881` | Porta da ponte até o painel web dos roteadores (**Pontos → Acessar roteador**) |
| `VPN_ECO_INTERVALO` / `VPN_ECO_FALHAS` | `5` / `4` | Velocidade para detectar ponto que caiu: ~5×4 = 20 s. Em links muito instáveis, aumente (ex.: 10 e 6) |
| `INSTALL_DIR` | `/opt/Tunelo` | Onde instalar |
| `CONFIGURE_FIREWALL` | `yes` | Libera as portas no UFW (se ele estiver ativo) |

### O que o instalador faz

1. **Confere o servidor:** precisa ser root e KVM (OpenVZ/LXC não suportam PPP).
2. **Instala o Docker**, se não tiver (script oficial).
3. **Carrega os módulos PPP/L2TP** do kernel e deixa configurado para o boot.
4. **Checa as portas:**
   - aborta se a 1701/UDP já for de outra VPN;
   - usa 8880/8443 se a 80/443 já forem de um Apache/Nginx;
   - libera as portas no UFW.
5. **Baixa o código** em `/opt/Tunelo` (ou atualiza, se já existir).
6. **Cria o `.env`** com segredos aleatórios. Na reinstalação, reaproveita o existente.
7. **Sobe os containers**, espera a API e mostra o resumo com o código.

**Rodar de novo é seguro:** serve para **atualizar** o Tunelo, porque mantém o `.env`, o banco e os pontos.

> ⚠️ **Firewall do provedor:** o script libera o UFW, mas não o firewall do **painel web do
> provedor** (Security Group, Security List...). Libere lá **1701/UDP**, a porta do painel e a **8881/TCP** (ponte)
> (veja o [passo 5.2](#52-firewall-do-provedor-muito-importante)).

Depois da instalação, siga para o [primeiro acesso](#9-primeiro-acesso) e o
[cadastro do primeiro ponto](#10-cadastrar-e-configurar-o-primeiro-ponto).

---

## Instalação manual (passo a passo)

Se preferir entender ou fazer cada etapa à mão, este guia leva uma VPS "zerada" até o primeiro
ponto imprimindo. Tempo estimado: **20 a 30 minutos**.

- [1. Requisitos](#1-requisitos)
- [2. Acessar a VPS](#2-acessar-a-vps)
- [3. Instalar o Docker](#3-instalar-o-docker)
- [4. Preparar o kernel (PPP)](#4-preparar-o-kernel-ppp)
- [5. Liberar as portas](#5-liberar-as-portas)
- [6. (Opcional) Domínio e HTTPS](#6-opcional-domínio-e-https)
- [7. Baixar e configurar o Tunelo](#7-baixar-e-configurar-o-tunelo)
- [8. Subir](#8-subir)
- [9. Primeiro acesso](#9-primeiro-acesso)
- [10. Cadastrar e configurar o primeiro ponto](#10-cadastrar-e-configurar-o-primeiro-ponto)
- [11. Testar a impressão](#11-testar-a-impressão)
- [12. Problemas comuns](#12-problemas-comuns)
- [13. Atualizar, backup e comandos úteis](#13-atualizar-backup-e-comandos-úteis)

---

## 1. Requisitos

| Item | Mínimo |
|---|---|
| VPS | **KVM** (não OpenVZ/LXC), Ubuntu 22.04/24.04 ou Debian 12 |
| Recursos | 1 vCPU, 1 GB de RAM, 10 GB de disco |
| Rede | **IP público fixo** (IPv4) |
| Domínio | Opcional, mas recomendado para ter HTTPS |
| No ponto | Roteador com cliente **L2TP** e **servidor virtual** (ex.: TP-Link Archer C20) e uma impressora de rede |

> **Por que KVM?** A VPN cria interfaces PPP no kernel. Em VPS do tipo OpenVZ/LXC o kernel é
> compartilhado e normalmente não permite isso. Se o seu provedor não informar, veja o passo 4: o
> próprio teste mostra se funciona.

## 2. Acessar a VPS

```bash
ssh root@IP_DA_VPS
```

Atualize o sistema:

```bash
apt update && apt upgrade -y
apt install -y git curl ufw
```

## 3. Instalar o Docker

O jeito mais simples é o script oficial do Docker:

```bash
curl -fsSL https://get.docker.com | sh
docker --version
docker compose version
```

(Opcional) Se for usar um usuário que não é root:

```bash
usermod -aG docker SEU_USUARIO   # depois saia e entre de novo no SSH
```

## 4. Preparar o kernel (PPP)

Carregue os módulos usados pelo L2TP/PPP:

```bash
modprobe ppp_generic ppp_async ppp_mppe l2tp_ppp
```

Para carregar sozinho a cada reinício:

```bash
cat > /etc/modules-load.d/tunelo.conf <<'EOF'
ppp_generic
ppp_async
ppp_mppe
l2tp_ppp
EOF
```

Confira:

```bash
ls -l /dev/ppp      # deve existir:  crw------- ... /dev/ppp
lsmod | grep ppp    # deve listar ppp_generic, ppp_async...
```

Se `/dev/ppp` não existir e o `modprobe` der erro, a VPS provavelmente é OpenVZ/LXC e **não vai
funcionar**. Peça ao provedor uma VPS KVM.

## 5. Liberar as portas

| Porta | Protocolo | Para quê |
|---|---|---|
| **1701** | **UDP** | VPN L2TP (os roteadores dos pontos discam aqui) |
| 80 | TCP | Painel (HTTP) e emissão do certificado HTTPS |
| 443 | TCP e UDP | Painel e API em HTTPS |
| 8881 | TCP | Ponte até o painel web dos roteadores (acesso remoto pelo Tunelo) |
| 22 | TCP | Seu SSH (não se tranque para fora!) |

### 5.1 Firewall do servidor (UFW)

```bash
ufw allow OpenSSH          # PRIMEIRO isso, senão você perde o acesso SSH
ufw allow 1701/udp
ufw allow 80/tcp
ufw allow 443/tcp
ufw allow 443/udp
ufw enable
ufw status
```

> O Docker publica as portas mexendo direto no iptables, então os containers podem ficar acessíveis
> mesmo com regras do UFW. Isso não atrapalha aqui, porque só publicamos as portas acima.

### 5.2 Firewall do provedor (muito importante)

Muitos provedores têm **um firewall próprio no painel web**, por fora da VPS. Se ele bloquear,
nada do que você fizer no UFW resolve. Procure no painel algo como *Firewall*, *Security Group*,
*Security List* ou *Network Rules* e libere as mesmas portas (**1701/UDP**, 80/TCP, 443/TCP+UDP).

- **AWS (Lightsail/EC2):** *Networking / Security Groups* → adicionar regras de entrada.
- **Oracle Cloud:** *Security List* da VCN **e** o iptables da própria imagem (as imagens Oracle vêm com regras restritivas):
  ```bash
  iptables -I INPUT -p udp --dport 1701 -j ACCEPT
  iptables -I INPUT -p tcp -m multiport --dports 80,443 -j ACCEPT
  netfilter-persistent save
  ```
- **Hetzner / DigitalOcean / Vultr / Contabo / Hostinger:** se você criou um *Firewall* no painel, adicione as regras nele. Se não criou, normalmente está tudo liberado.

### 5.3 Conferir se a 1701/UDP está chegando

Na VPS, deixe rodando:

```bash
apt install -y tcpdump
tcpdump -ni any udp port 1701
```

Depois que um roteador tentar conectar (passo 10), devem aparecer pacotes aqui. Se não aparecer
nada, é firewall (do provedor ou do servidor) ou o roteador está configurado com o IP errado.

## 6. (Opcional) Domínio e HTTPS

Com um domínio, o Caddy emite o certificado HTTPS sozinho (Let's Encrypt).

1. No seu provedor de DNS, crie um registro **A**: `tunelo.seudominio.com → IP_DA_VPS`.
2. Espere propagar e confira:
   ```bash
   dig +short tunelo.seudominio.com    # deve responder o IP da VPS
   ```
3. No `.env` (passo 7), use `DOMAIN=tunelo.seudominio.com`.

Sem domínio, use `DOMAIN=:80` e acesse por `http://IP_DA_VPS`. Funciona, mas sem HTTPS: use só para teste.

## 7. Baixar e configurar o Tunelo

```bash
cd /opt
git clone https://github.com/joaoarebalo/Tunelo.git
cd Tunelo
cp .env.example .env
```

Gere segredos aleatórios:

```bash
openssl rand -hex 24   # rode duas vezes: um para INTERNAL_SECRET, outro para POSTGRES_PASSWORD
```

Edite o `.env`:

```bash
nano .env
```

```ini
PUBLIC_HOST=203.0.113.10            # IP público (ou domínio) da VPS: é o "servidor VPN" do roteador
DOMAIN=tunelo.seudominio.com        # ou :80 se não tiver domínio
INTERNAL_SECRET=cole-aqui-o-primeiro-valor
POSTGRES_PASSWORD=cole-aqui-o-segundo-valor
TZ=America/Sao_Paulo
```

Salve (`Ctrl+O`, `Enter`, `Ctrl+X`) e proteja o arquivo:

```bash
chmod 600 .env
```

## 8. Subir

```bash
docker compose up -d --build
```

A primeira vez demora alguns minutos (compila a API e o painel). Depois:

```bash
docker compose ps
```

Os quatro serviços (`db`, `vpn`, `api`, `web`) devem aparecer como `running`/`healthy`.

```bash
docker compose logs vpn   # deve mostrar: [tunelo-vpn] L2TP escutando em 1701/udp
docker compose logs api   # deve mostrar o código de PRIMEIRO ACESSO
```

## 9. Primeiro acesso

Pegue o código de instalação:

```bash
docker compose logs api | grep -A4 "PRIMEIRO ACESSO"
```

```
==================================================================
  TUNELO - PRIMEIRO ACESSO
  Nenhum administrador cadastrado ainda.
  Abra o painel no navegador e use este código de instalação:

      K7PQ-2MXN-8RTA
```

Abra `https://tunelo.seudominio.com` (ou `http://IP_DA_VPS`). A tela de **Primeiro acesso** pede:

- o **código de instalação** acima;
- seu nome, login e senha (mínimo 10 caracteres).

Pronto: você entra no painel. Esse passo só existe enquanto não há administrador. Depois disso a
tela vira login normal. Se reiniciar a API antes de criar o admin, o código muda (pegue de novo no log).

## 10. Cadastrar e configurar o primeiro ponto

1. No painel: **Pontos → + Novo ponto** → dê um nome (ex.: *Cozinha Unidade Centro*).
2. O Tunelo mostra **servidor, usuário, senha e o IP fixo do túnel**, com o passo a passo do roteador.
3. No **TP-Link Archer C20** (acesse `http://192.168.0.1` conectado nele; os menus variam um pouco por firmware):

   | Onde | O que configurar |
   |---|---|
   | Rede → Internet (WAN) | Tipo de conexão: **L2TP** |
   | | Usuário / Senha: os gerados pelo Tunelo |
   | | IP/Domínio do servidor VPN: o `PUBLIC_HOST` |
   | | Endereço secundário: **IP dinâmico** (a internet do local chega por ele) |
   | | Modo de conexão: **Conectar automaticamente** → Salvar |
   | Rede → LAN / DHCP | Endereço inicial **=** final, ex.: `192.168.0.100` a `192.168.0.100` (só a impressora recebe IP) |
   | Encaminhamento (NAT) → Servidor virtual | Porta externa **9100**, IP interno `192.168.0.100`, porta interna **9100**, protocolo **TCP** |

4. Ligue a porta **WAN** do Archer na internet do local (o roteador/modem que já existe) e a **impressora** numa porta LAN do Archer.
5. Em até um minuto o ponto aparece como **Online** (verde) no painel.

> **Dica:** se o DHCP com um único endereço segurar o IP de uma impressora antiga, reinicie o
> roteador ou configure uma reserva de endereço pelo MAC da impressora.

## 11. Testar a impressão

- **Pelo painel:** **Pontos → Imprimir teste**. A etiqueta de teste deve sair, e em **Impressões** o status vira `Sucesso`.
- **Pela API:** crie um token em **Tokens de API** e:

  ```bash
  curl -X POST https://tunelo.seudominio.com/api/v1/impressoes \
    -H "Authorization: Bearer tun_SEU_TOKEN" \
    -H "Content-Type: application/json" \
    -d '{"ponto":"Cozinha Unidade Centro","zpl":"^XA^FO50,50^A0N,40,40^FDOla!^FS^XZ","copias":1}'
  ```

**Sem impressora à mão?** Ligue um notebook na LAN do Archer com o IP `192.168.0.100` e rode um
simulador que grava o que chega na 9100:

```bash
nc -lk 9100 > etiquetas.zpl
```

## 12. Problemas comuns

| Sintoma | Causa provável | O que fazer |
|---|---|---|
| `docker compose logs vpn` mostra **"/dev/ppp não existe"** | Módulos PPP não carregados ou VPS OpenVZ/LXC | Passo 4. Se o `modprobe` falhar, troque para uma VPS KVM |
| Ponto **nunca fica online** e o `tcpdump` (5.3) não mostra nada | Porta 1701/UDP bloqueada | Libere no **firewall do provedor** e no UFW (passo 5) |
| `tcpdump` mostra pacotes, mas o ponto não conecta | Usuário/senha errados ou ponto revogado | Confira em *Configurar roteador*. Veja `docker compose logs vpn` (erros de autenticação do pppd) |
| Ponto **Online**, mas estado **Incomum** (laranja) | Túnel ok, impressora não responde na 9100 | Impressora ligada? Com IP `192.168.0.100`? Servidor virtual da 9100 criado? |
| Estado **Alerta** (amarelo) | Impressora sem papel, pausada ou com a cabeça aberta | Resolva na impressora. A fila retoma sozinha |
| Impressões ficam **Pendente** | Ponto offline (esperam o túnel voltar) | Veja em **Alarmes** |
| Impressão **Incerta** | A conexão caiu durante o envio | Confira se saiu. Se não saiu, clique em **Reenviar** |
| HTTPS não funciona / erro de certificado | DNS não aponta para a VPS ou porta 80 fechada | `dig +short SEU_DOMINIO` e passo 5. Veja `docker compose logs web` |
| Esqueci o código de primeiro acesso | Ele está no log | `docker compose logs api \| grep -A4 "PRIMEIRO ACESSO"` |
| Perdi a senha do único admin | — | `docker compose exec db psql -U tunelo -c 'DELETE FROM "Usuarios";'` e depois `docker compose restart api`. O primeiro acesso volta (pontos e histórico continuam) |

## 13. Atualizar, backup e comandos úteis

**Atualizar para a versão mais nova:**

```bash
cd /opt/Tunelo
git pull
docker compose up -d --build
```

**Backup do banco:**

```bash
docker compose exec db pg_dump -U tunelo tunelo > backup-$(date +%F).sql
```

**Restaurar:**

```bash
cat backup-2026-12-01.sql | docker compose exec -T db psql -U tunelo tunelo
```

**Comandos úteis:**

```bash
docker compose ps                     # estado dos serviços
docker compose logs -f api            # logs da API ao vivo
docker compose logs -f vpn            # conexões/quedas do L2TP
docker compose exec vpn ip addr       # interfaces pppN ativas (um por ponto conectado)
docker compose exec vpn cat /data/chap-secrets   # credenciais ativas (gerado pela API)
docker compose restart                # reinicia tudo
docker compose down                   # para tudo (os dados ficam nos volumes)
```
