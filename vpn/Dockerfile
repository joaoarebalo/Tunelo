# Tunelo VPN — servidor L2TP puro (sem IPsec), compatível com roteadores
# domésticos que oferecem L2TP como tipo de conexão WAN (ex.: TP-Link Archer C20).
FROM debian:bookworm-slim

RUN apt-get update \
 && apt-get install -y --no-install-recommends xl2tpd ppp iproute2 procps kmod curl ca-certificates \
 && rm -rf /var/lib/apt/lists/*

COPY xl2tpd.conf /etc/xl2tpd/xl2tpd.conf
COPY options.xl2tpd /etc/ppp/options.xl2tpd
# Substitui os ip-up/ip-down do Debian (que usam run-parts e perdem o PID do pppd)
COPY scripts/ip-up /etc/ppp/ip-up
COPY scripts/ip-down /etc/ppp/ip-down
COPY scripts/entrypoint.sh /entrypoint.sh
COPY scripts/guard.sh /usr/local/bin/tunelo-guard

RUN sed -i 's/\r$//' /entrypoint.sh /usr/local/bin/tunelo-guard /etc/ppp/ip-up /etc/ppp/ip-down \
 && chmod +x /entrypoint.sh /usr/local/bin/tunelo-guard /etc/ppp/ip-up /etc/ppp/ip-down

# 1701/udp: L2TP
EXPOSE 1701/udp
ENTRYPOINT ["/entrypoint.sh"]
