#!/usr/bin/env bash
# =============================================================================
#  Tunelo — instalador de um comando
#
#  Uso (na VPS, como root):
#    curl -fsSL https://raw.githubusercontent.com/joaoarebalo/Tunelo/main/install.sh | bash
#
#  Com configurações (todas opcionais):
#    curl -fsSL https://raw.githubusercontent.com/joaoarebalo/Tunelo/main/install.sh \
#      | DOMAIN=tunelo.seudominio.com bash
#
#  O script é idempotente: rodar de novo atualiza o código e reaproveita o .env.
# =============================================================================
set -euo pipefail

# ----------------------------- CONFIGURAÇÕES ---------------------------------
# Tudo pode vir por variável de ambiente. Vazio = detecta sozinho.
DOMAIN="${DOMAIN:-}"             # domínio para HTTPS automático (vazio = acesso por IP, só HTTP)
PUBLIC_HOST="${PUBLIC_HOST:-}"   # IP/domínio público que o roteador vai discar (vazio = detecta)
HTTP_PORT="${HTTP_PORT:-}"       # porta do painel (vazio = 80, ou 8880 se a 80 estiver ocupada)
HTTPS_PORT="${HTTPS_PORT:-}"     # porta HTTPS (vazio = 443, ou 8443 se a 443 estiver ocupada)
ROUTER_PROXY_PORT="${ROUTER_PROXY_PORT:-}"  # porta da ponte até o painel dos roteadores (vazio = 8881)
INSTALL_DIR="${INSTALL_DIR:-/opt/Tunelo}"
REPO="${REPO:-https://github.com/joaoarebalo/Tunelo.git}"
BRANCH="${BRANCH:-main}"
TZ_VALUE="${TZ:-America/Sao_Paulo}"
CONFIGURE_FIREWALL="${CONFIGURE_FIREWALL:-yes}"   # libera as portas no UFW, se ele estiver ativo
# -----------------------------------------------------------------------------

verde=$'\e[32m'; amarelo=$'\e[33m'; vermelho=$'\e[31m'; azul=$'\e[36m'; negrito=$'\e[1m'; fim=$'\e[0m'
passo() { echo; echo "${azul}${negrito}==> $*${fim}"; }
ok()    { echo "    ${verde}✔${fim} $*"; }
aviso() { echo "    ${amarelo}!${fim} $*"; }
erro()  { echo; echo "${vermelho}${negrito}✘ $*${fim}" >&2; exit 1; }
porta_tcp_ocupada() { ss -tlnH "sport = :$1" 2>/dev/null | grep -q .; }
porta_udp_ocupada() { ss -ulnH "sport = :$1" 2>/dev/null | grep -q .; }

echo "${negrito}"
echo "  ┌───────────────────────────────────────────────┐"
echo "  │  Tunelo · impressão remota sem computador local │"
echo "  └───────────────────────────────────────────────┘${fim}"

# ---------------------------------------------------------------- 1. checagens
passo "1/7 Verificando o servidor"
[ "$(id -u)" -eq 0 ] || erro "Rode como root (ex.: sudo -i e depois o comando)."
[ -f /etc/os-release ] && . /etc/os-release
case "${ID:-}" in
  ubuntu|debian) ok "Sistema: ${PRETTY_NAME}" ;;
  *) aviso "Sistema ${PRETTY_NAME:-desconhecido} não testado (recomendado: Ubuntu 22.04/24.04 ou Debian 12)" ;;
esac
VIRT="$(systemd-detect-virt 2>/dev/null || echo desconhecida)"
case "$VIRT" in
  openvz|lxc|lxc-libvirt) erro "VPS do tipo $VIRT não permite PPP no kernel. Use uma VPS KVM." ;;
  *) ok "Virtualização: $VIRT" ;;
esac
export DEBIAN_FRONTEND=noninteractive
command -v curl >/dev/null && command -v git >/dev/null && command -v ss >/dev/null && command -v openssl >/dev/null \
  || { apt-get update -qq </dev/null && apt-get install -y -qq curl git iproute2 openssl ca-certificates </dev/null >/dev/null; }
ok "Ferramentas básicas presentes (curl, git, ss, openssl)"

# ------------------------------------------------------------------ 2. docker
passo "2/7 Docker"
if ! command -v docker >/dev/null; then
  aviso "Docker não encontrado: instalando (script oficial get.docker.com)..."
  curl -fsSL https://get.docker.com | sh >/dev/null
fi
docker compose version >/dev/null 2>&1 || erro "Plugin 'docker compose' não encontrado. Atualize o Docker."
systemctl enable --now docker >/dev/null 2>&1 || true
ok "$(docker --version)"

# --------------------------------------------------------------- 3. kernel PPP
passo "3/7 Kernel (PPP/L2TP)"
for m in ppp_generic ppp_async ppp_mppe l2tp_ppp; do modprobe "$m" 2>/dev/null || true; done
printf '%s\n' ppp_generic ppp_async ppp_mppe l2tp_ppp > /etc/modules-load.d/tunelo.conf
[ -c /dev/ppp ] || erro "/dev/ppp não existe: o kernel desta VPS não suporta PPP. Use uma VPS KVM."
ok "Módulos PPP carregados (e configurados para carregar no boot)"

# ---------------------------------------------------------------- 4. portas
passo "4/7 Portas"
if porta_udp_ocupada 1701 && ! docker ps --format '{{.Names}}' | grep -q '^tunelo-vpn'; then
  QUEM="$(ss -ulnpH 'sport = :1701' | sed -n 's/.*users:(("\([^"]*\)".*/\1/p' | head -1)"
  erro "A porta 1701/UDP já está em uso por '${QUEM:-outro processo}' (outra VPN L2TP?).
   Pare esse serviço antes (ex.: systemctl disable --now xl2tpd) e rode o instalador de novo."
fi
ok "1701/UDP (VPN L2TP) disponível"

ENV_FILE="$INSTALL_DIR/.env"
if [ -f "$ENV_FILE" ]; then
  # Reinstalação: mantém as portas já escolhidas
  HTTP_PORT="${HTTP_PORT:-$(grep -E '^HTTP_PORT=' "$ENV_FILE" | cut -d= -f2 || true)}"
  HTTPS_PORT="${HTTPS_PORT:-$(grep -E '^HTTPS_PORT=' "$ENV_FILE" | cut -d= -f2 || true)}"
  ROUTER_PROXY_PORT="${ROUTER_PROXY_PORT:-$(grep -E '^ROUTER_PROXY_PORT=' "$ENV_FILE" | cut -d= -f2 || true)}"
fi
tunelo_rodando() { docker ps --format '{{.Names}}' | grep -q '^tunelo-web'; }
if [ -z "$HTTP_PORT" ]; then
  if porta_tcp_ocupada 80 && ! tunelo_rodando; then HTTP_PORT=8880; aviso "Porta 80 ocupada (Apache/Nginx?): painel vai na $HTTP_PORT"; else HTTP_PORT=80; fi
fi
if [ -z "$HTTPS_PORT" ]; then
  if porta_tcp_ocupada 443 && ! tunelo_rodando; then HTTPS_PORT=8443; else HTTPS_PORT=443; fi
fi
if [ -z "$ROUTER_PROXY_PORT" ]; then
  ROUTER_PROXY_PORT=8881
  if porta_tcp_ocupada 8881 && ! docker ps --format '{{.Names}}' | grep -q '^tunelo-vpn'; then ROUTER_PROXY_PORT=8882; fi
fi
if [ -n "$DOMAIN" ] && { [ "$HTTP_PORT" != 80 ] || [ "$HTTPS_PORT" != 443 ]; }; then
  aviso "Com domínio, o HTTPS automático precisa das portas 80 e 443 livres. Sem elas o certificado não é emitido."
fi
ok "Painel: HTTP $HTTP_PORT / HTTPS $HTTPS_PORT · Ponte dos roteadores: $ROUTER_PROXY_PORT"

if [ "$CONFIGURE_FIREWALL" = yes ] && command -v ufw >/dev/null && ufw status | grep -q "Status: active"; then
  ufw allow 1701/udp comment 'Tunelo VPN L2TP' >/dev/null
  ufw allow "$HTTP_PORT"/tcp comment 'Tunelo painel' >/dev/null
  ufw allow "$HTTPS_PORT"/tcp comment 'Tunelo painel HTTPS' >/dev/null
  ufw allow "$ROUTER_PROXY_PORT"/tcp comment 'Tunelo ponte roteadores' >/dev/null
  ok "UFW: liberadas 1701/udp, $HTTP_PORT/tcp, $HTTPS_PORT/tcp e $ROUTER_PROXY_PORT/tcp"
else
  aviso "UFW inativo ou ignorado: confira o firewall do PROVEDOR (1701/UDP, $HTTP_PORT, $HTTPS_PORT e $ROUTER_PROXY_PORT/TCP)"
fi

# ------------------------------------------------------------------ 5. código
passo "5/7 Código"
if [ -d "$INSTALL_DIR/.git" ]; then
  git -C "$INSTALL_DIR" fetch -q origin "$BRANCH"
  git -C "$INSTALL_DIR" checkout -q "$BRANCH"
  git -C "$INSTALL_DIR" reset -q --hard "origin/$BRANCH"
  ok "Atualizado em $INSTALL_DIR ($(git -C "$INSTALL_DIR" log --oneline -1))"
else
  git clone -q --branch "$BRANCH" "$REPO" "$INSTALL_DIR"
  ok "Baixado em $INSTALL_DIR ($(git -C "$INSTALL_DIR" log --oneline -1))"
fi

# ----------------------------------------------------------------- 6. .env
passo "6/7 Configuração (.env)"
if [ -z "$PUBLIC_HOST" ]; then
  if [ -n "$DOMAIN" ]; then
    PUBLIC_HOST="$DOMAIN"
  else
    PUBLIC_HOST="$(ip -4 route get 1.1.1.1 2>/dev/null | sed -n 's/.* src \([0-9.]*\).*/\1/p')"
    case "$PUBLIC_HOST" in 10.*|172.1[6-9].*|172.2?.*|172.3[01].*|192.168.*|"")
      PUBLIC_HOST="$(curl -fsS -m 5 https://api.ipify.org 2>/dev/null || echo "")" ;;
    esac
  fi
fi
[ -n "$PUBLIC_HOST" ] || erro "Não consegui descobrir o IP público. Rode com PUBLIC_HOST=SEU_IP."

if [ -f "$ENV_FILE" ]; then
  # mantém os segredos existentes; só atualiza o que foi informado/detectado
  atualizar() { if grep -qE "^$1=" "$ENV_FILE"; then sed -i "s|^$1=.*|$1=$2|" "$ENV_FILE"; else echo "$1=$2" >> "$ENV_FILE"; fi; }
  atualizar PUBLIC_HOST "$PUBLIC_HOST"
  atualizar DOMAIN "${DOMAIN:-:80}"
  atualizar HTTP_PORT "$HTTP_PORT"
  atualizar HTTPS_PORT "$HTTPS_PORT"
  atualizar ROUTER_PROXY_PORT "$ROUTER_PROXY_PORT"
  ok ".env existente reaproveitado (segredos mantidos)"
else
  cat > "$ENV_FILE" <<EOF
# Gerado pelo install.sh em $(date -Iseconds)
PUBLIC_HOST=$PUBLIC_HOST
DOMAIN=${DOMAIN:-:80}
INTERNAL_SECRET=$(openssl rand -hex 24)
POSTGRES_PASSWORD=$(openssl rand -hex 24)
HTTP_PORT=$HTTP_PORT
HTTPS_PORT=$HTTPS_PORT
ROUTER_PROXY_PORT=$ROUTER_PROXY_PORT
TZ=$TZ_VALUE
EOF
  ok ".env criado com segredos aleatórios"
fi
chmod 600 "$ENV_FILE"
ok "Servidor VPN (para os roteadores): $PUBLIC_HOST"

# ------------------------------------------------------------------ 7. subir
passo "7/7 Subindo os containers (a primeira vez leva alguns minutos)"
cd "$INSTALL_DIR"
docker compose up -d --build --remove-orphans </dev/null 2>&1 | grep -E "Built|Started|Healthy|Running|Error|error" | sed 's/^/    /' || true

echo -n "    aguardando a API"
CODIGO=""; PRONTO=""
for _ in $(seq 1 60); do
  if docker compose logs api 2>/dev/null | grep -q "Application started"; then PRONTO=1; fi
  CODIGO="$(docker compose logs api 2>/dev/null | grep -oE '[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}' | tail -1 || true)"
  [ -n "$PRONTO" ] && break
  echo -n "."; sleep 2
done
echo
[ -n "$PRONTO" ] || { docker compose ps; erro "A API não subiu. Veja: cd $INSTALL_DIR && docker compose logs api"; }
ok "Todos os serviços no ar:"
docker compose ps --format '{{.Service}}: {{.Status}}' | sed 's/^/      /'

# ------------------------------------------------------------------ resumo
if [ -n "$DOMAIN" ]; then URL="https://$DOMAIN"; elif [ "$HTTP_PORT" = 80 ]; then URL="http://$PUBLIC_HOST"; else URL="http://$PUBLIC_HOST:$HTTP_PORT"; fi
JA_TEM_ADMIN="$(curl -fsS -m 5 "http://127.0.0.1:$HTTP_PORT/api/setup/status" 2>/dev/null | grep -q '"precisaSetup":false' && echo 1 || true)"

echo
echo "${verde}${negrito}  ✔ Tunelo instalado!${fim}"
echo
echo "    Painel ............ ${negrito}$URL${fim}"
if [ -n "$JA_TEM_ADMIN" ]; then
  echo "    Administrador ..... já cadastrado (faça login)"
elif [ -n "$CODIGO" ]; then
  echo "    Código de acesso .. ${negrito}${amarelo}$CODIGO${fim}  (use na tela de Primeiro acesso)"
fi
echo "    Servidor VPN ...... $PUBLIC_HOST  (L2TP, porta 1701/UDP)"
echo "    Ponte roteadores .. porta $ROUTER_PROXY_PORT  (Pontos → Acessar roteador)"
echo "    Pasta ............. $INSTALL_DIR"
echo
if [ -n "$JA_TEM_ADMIN" ]; then
  echo "    Próximos passos: entre no painel e cadastre/gerencie os pontos."
else
  echo "    Próximos passos: abra o painel, crie o admin com o código e cadastre o primeiro ponto."
fi
echo "    Logs: cd $INSTALL_DIR && docker compose logs -f api"
echo
