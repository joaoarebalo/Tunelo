import { useCallback, useEffect, useState } from 'react'
import type { Ponto, StatusImpressao, StatusImpressora } from './api'

/**
 * Estado consolidado do ponto, no estilo dos monitores de rede:
 * up (verde) · alerta (amarelo) · incomum (laranja) · offline (vermelho) · revogado (azul-acinzentado)
 */
export type Estado = 'up' | 'alerta' | 'incomum' | 'offline' | 'revogado'

export const ROTULO_ESTADO: Record<Estado, string> = {
  up: 'Online', alerta: 'Alerta', incomum: 'Incomum', offline: 'Offline', revogado: 'Revogado',
}

export function estadoPonto(p: Ponto): Estado {
  if (p.revogado) return 'revogado'
  if (!p.online) return 'offline'
  if (p.statusImpressora === 'Inacessivel') return 'incomum'
  if (p.statusImpressora === 'SemPapel' || p.statusImpressora === 'Pausada' || p.statusImpressora === 'CabecaAberta') return 'alerta'
  return 'up'
}

export function descricaoEstado(p: Ponto): string {
  switch (estadoPonto(p)) {
    case 'revogado': return 'Credenciais revogadas'
    case 'offline': return 'Túnel VPN desconectado'
    case 'incomum': return 'Túnel ok, impressora não responde'
    case 'alerta': return `Impressora: ${TXT_IMPRESSORA[p.statusImpressora][0]}`
    default: return p.statusImpressora === 'Ok' ? 'Túnel e impressora ok' : 'Túnel ok'
  }
}

export function contarEstados(pontos: Ponto[] | null) {
  const c: Record<Estado, number> = { up: 0, alerta: 0, incomum: 0, offline: 0, revogado: 0 }
  pontos?.forEach((p) => c[estadoPonto(p)]++)
  return c
}

export function BadgeEstado({ p }: { p: Ponto }) {
  const e = estadoPonto(p)
  return <span className={`estado ${e}`}>{ROTULO_ESTADO[e]}</span>
}

/** Busca dados e atualiza a cada `intervalo` ms. */
export function usePolling<T>(buscar: () => Promise<T>, intervalo = 5000, deps: unknown[] = []) {
  const [dados, setDados] = useState<T | null>(null)
  const [erro, setErro] = useState<string | null>(null)

  const recarregar = useCallback(async () => {
    try {
      setDados(await buscar())
      setErro(null)
    } catch (e) {
      setErro((e as Error).message)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps)

  useEffect(() => {
    recarregar()
    const t = setInterval(recarregar, intervalo)
    return () => clearInterval(t)
  }, [recarregar, intervalo])

  return { dados, erro, recarregar }
}

export function dataHora(iso: string | null | undefined) {
  if (!iso) return '—'
  return new Date(iso).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'medium' })
}

export function ha(iso: string | null | undefined) {
  if (!iso) return '—'
  const s = Math.round((Date.now() - new Date(iso).getTime()) / 1000)
  if (s < 60) return `há ${s}s`
  if (s < 3600) return `há ${Math.floor(s / 60)} min`
  if (s < 86400) return `há ${Math.floor(s / 3600)} h`
  return `há ${Math.floor(s / 86400)} d`
}

const COR_IMPRESSAO: Record<StatusImpressao, string> = {
  Pendente: 'azul', Processando: 'azul', Sucesso: 'verde', Falha: 'vermelho', Incerto: 'amarelo',
}
export function BadgeImpressao({ s }: { s: StatusImpressao }) {
  return <span className={`badge ${COR_IMPRESSAO[s]}`}>{s}</span>
}

const TXT_IMPRESSORA: Record<StatusImpressora, [string, string]> = {
  Desconhecido: ['Desconhecido', 'cinza'], Ok: ['OK', 'verde'], SemPapel: ['Sem papel', 'amarelo'],
  Pausada: ['Pausada', 'amarelo'], CabecaAberta: ['Cabeça aberta', 'amarelo'], Inacessivel: ['Inacessível', 'vermelho'],
}
export function BadgeImpressora({ s }: { s: StatusImpressora }) {
  const [txt, cor] = TXT_IMPRESSORA[s]
  return <span className={`badge ${cor}`}>{txt}</span>
}

export function Online({ online, revogado }: { online: boolean; revogado: boolean }) {
  if (revogado) return <span className="badge cinza">Revogado</span>
  return <span className={`status ${online ? 'on' : 'off'}`}>{online ? 'Online' : 'Offline'}</span>
}
