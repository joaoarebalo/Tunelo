import { useState } from 'react'
import { api } from '../api'
import { dataHora, usePolling } from '../util'

const TIPOS = ['VPN_CONECTOU', 'VPN_CAIU', 'IMPRESSAO', 'IMPRESSORA', 'PONTO_CRIADO', 'PONTO_REVOGADO', 'PONTO_REATIVADO', 'TOKEN', 'SISTEMA']

export default function Logs() {
  const [pontoId, setPontoId] = useState('')
  const [tipo, setTipo] = useState('')
  const pontos = usePolling(api.pontos, 30000)
  const { dados, erro } = usePolling(() => api.eventos({ pontoId, tipo }), 4000, [pontoId, tipo])
  const nomes = new Map(pontos.dados?.map((p) => [p.id, p.nome]))

  return (
    <>
      <div className="filtros">
        <select value={pontoId} onChange={(e) => setPontoId(e.target.value)}>
          <option value="">Todos os pontos</option>
          {pontos.dados?.map((p) => <option key={p.id} value={p.id}>{p.nome}</option>)}
        </select>
        <select value={tipo} onChange={(e) => setTipo(e.target.value)}>
          <option value="">Todos os tipos</option>
          {TIPOS.map((t) => <option key={t}>{t}</option>)}
        </select>
      </div>
      {erro && <p className="erro">{erro}</p>}
      <section className="painel">
        <table>
          <thead><tr><th>Quando</th><th>Tipo</th><th>Ponto</th><th>Mensagem</th></tr></thead>
          <tbody>
            {dados?.map((e) => (
              <tr key={e.id} className={`log-${e.nivel}`}>
                <td className="nowrap">{dataHora(e.criadoEm)}</td>
                <td><span className="tag">{e.tipo}</span></td>
                <td>{e.pontoId ? nomes.get(e.pontoId) ?? '—' : '—'}</td>
                <td>{e.mensagem}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </>
  )
}
