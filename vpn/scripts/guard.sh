#!/bin/bash
# Vigia de revogação.
# A API remove o ponto revogado do chap-secrets; isso impede novas conexões,
# mas não derruba a sessão que já está ativa. Este laço faz essa parte:
# qualquer sessão cujo usuário não esteja mais no arquivo é encerrada.
SECRETS=/data/chap-secrets
while true; do
  for f in /data/sessions/*; do
    [ -f "$f" ] || continue
    read -r user pid _ < "$f"
    if ! grep -q "^\"$user\" " "$SECRETS" 2>/dev/null; then
      echo "[tunelo-guard] derrubando sessão revogada: $user (pid $pid)"
      kill "$pid" 2>/dev/null || true
      rm -f "$f"
    fi
  done
  sleep 5
done
