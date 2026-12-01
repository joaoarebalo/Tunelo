import { api } from '../api'
import type { Pagina } from '../App'
import { BadgeEstado, BadgeImpressao, dataHora, descricaoEstado, estadoPonto, ha, usePolling } from '../util'

const SEVERIDADE = { offline: 0, incomum: 1, alerta: 2, up: 9, revogado: 9 }

/** Tudo que precisa de atenção: pontos com problema e impressões que falharam ou ficaram incertas. */
export default function Alarmes({ irPara }: { irPara: (p: Pagina) => void }) {
  const pontos = usePolling(api.pontos, 5000)
  const falhas = usePolling(() => api.impressoes({ status: 'Falha' }), 5000)
  const incertas = usePolling(() => api.impressoes({ status: 'Incerto' }), 5000)

  const comProblema = (pontos.dados ?? [])
    .filter((p) => SEVERIDADE[estadoPonto(p)] < 9)
    .sort((a, b) => SEVERIDADE[estadoPonto(a)] - SEVERIDADE[estadoPonto(b)])

  const impressoes = [...(incertas.dados ?? []), ...(falhas.dados ?? [])]
    .sort((a, b) => b.atualizadoEm.localeCompare(a.atualizadoEm))
    .slice(0, 50)

  async function reenviar(id: string) {
    try { await api.reenviar(id); falhas.recarregar(); incertas.recarregar() } catch (e) { alert((e as Error).message) }
  }

  return (
    <>
      <section className="painel">
        <div className="painel-topo"><h3>Pontos com problema ({comProblema.length})</h3></div>
        {comProblema.length === 0 ? (
          <p className="tudo-ok">✓ Todos os pontos ativos estão online e com a impressora respondendo.</p>
        ) : (
          <table>
            <thead><tr><th>Estado</th><th>Ponto</th><th>Diagnóstico</th><th>Desde</th><th>O que fazer</th></tr></thead>
            <tbody>
              {comProblema.map((p) => (
                <tr key={p.id}>
                  <td><BadgeEstado p={p} /></td>
                  <td><strong>{p.nome}</strong><div className="muted mono pequeno">{p.tunnelIp}</div></td>
                  <td>{descricaoEstado(p)}</td>
                  <td>{ha(p.online ? p.statusImpressoraEm : p.ultimaQuedaEm)}</td>
                  <td className="muted pequeno">{dica(estadoPonto(p))}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      <section className="painel">
        <div className="painel-topo">
          <h3>Impressões com falha ou incertas ({impressoes.length})</h3>
          <button className="link" onClick={() => irPara('impressoes')}>todas as impressões ›</button>
        </div>
        {impressoes.length === 0 ? (
          <p className="tudo-ok">✓ Nenhuma impressão com falha ou incerta.</p>
        ) : (
          <table>
            <thead><tr><th>Status</th><th>Ponto</th><th>Quando</th><th>Tentativas</th><th>Motivo</th><th /></tr></thead>
            <tbody>
              {impressoes.map((i) => (
                <tr key={i.id}>
                  <td><BadgeImpressao s={i.status} /></td>
                  <td>{i.pontoNome}</td>
                  <td>{dataHora(i.atualizadoEm)}</td>
                  <td>{i.tentativas}</td>
                  <td className="muted pequeno">{i.erro}</td>
                  <td><button onClick={() => reenviar(i.id)}>Reenviar</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </>
  )
}

function dica(e: string) {
  switch (e) {
    case 'offline': return 'Verifique se o roteador do ponto está ligado e com internet. As impressões ficam na fila até o túnel voltar.'
    case 'incomum': return 'O túnel está ok: confira se a impressora está ligada, no cabo do roteador e com o IP do DHCP (servidor virtual na porta 9100).'
    case 'alerta': return 'Resolva na impressora (papel, pausa ou cabeça aberta). A fila retoma sozinha.'
    default: return ''
  }
}
