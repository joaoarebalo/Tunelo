#!/bin/bash
# Sobe o servidor L2TP do Tunelo.
set -e

DATA_DIR=/data
mkdir -p "$DATA_DIR/sessions" /var/run/xl2tpd

# Módulos do kernel (só funciona se /lib/modules do host estiver montado)
for m in ppp_generic ppp_async ppp_mppe l2tp_ppp; do modprobe "$m" 2>/dev/null || true; done

if [ ! -c /dev/ppp ]; then
  echo "[tunelo-vpn] ERRO: /dev/ppp não existe. Rode o container com privileged: true" >&2
  echo "[tunelo-vpn] e carregue os módulos no host: sudo modprobe ppp_generic ppp_async ppp_mppe" >&2
  exit 1
fi

# Isolamento: o servidor NÃO encaminha pacotes entre túneis.
# Um ponto nunca enxerga outro; só o próprio servidor alcança cada ponto.
sysctl -w net.ipv4.ip_forward=0 >/dev/null 2>&1 || true

# O pppd roda os scripts ip-up/ip-down com ambiente limpo; o segredo que eles
# usam para avisar a API vai para um arquivo legível só pelo root.
if [ -z "$INTERNAL_SECRET" ]; then
  echo "[tunelo-vpn] ERRO: defina INTERNAL_SECRET no .env" >&2
  exit 1
fi
mkdir -p /etc/tunelo
printf '%s' "$INTERNAL_SECRET" > /etc/tunelo/internal_secret
chmod 600 /etc/tunelo/internal_secret

# Velocidade de detecção de queda (eco LCP)
ECO_INTERVALO="${VPN_ECO_INTERVALO:-5}"
ECO_FALHAS="${VPN_ECO_FALHAS:-4}"
sed -i "s/^lcp-echo-interval .*/lcp-echo-interval $ECO_INTERVALO/; s/^lcp-echo-failure .*/lcp-echo-failure $ECO_FALHAS/" /etc/ppp/options.xl2tpd
echo "[tunelo-vpn] queda detectada em ~$((ECO_INTERVALO * ECO_FALHAS))s (eco a cada ${ECO_INTERVALO}s, ${ECO_FALHAS} falhas)"

# O arquivo de credenciais é gerado pela API (volume compartilhado).
touch "$DATA_DIR/chap-secrets"
chmod 600 "$DATA_DIR/chap-secrets"
# A API roda sem root (usuário "app", UID 1654 nas imagens .NET) e precisa
# reescrever o chap-secrets; as sessões continuam sendo gravadas pelo root.
chown 1654:1654 "$DATA_DIR" "$DATA_DIR/chap-secrets"
ln -sf "$DATA_DIR/chap-secrets" /etc/ppp/chap-secrets

# Sessões antigas de uma execução anterior não valem mais
rm -f "$DATA_DIR"/sessions/* 2>/dev/null || true

# Vigia que derruba sessões de pontos revogados
/usr/local/bin/tunelo-guard &

echo "[tunelo-vpn] L2TP escutando em 1701/udp"
exec xl2tpd -D -c /etc/xl2tpd/xl2tpd.conf
