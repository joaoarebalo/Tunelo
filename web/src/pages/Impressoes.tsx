import { useState } from 'react'
import { api, type StatusImpressao } from '../api'
import { BadgeImpressao, dataHora, usePolling } from '../util'

const STATUS: StatusImpressao[] = ['Pendente', 'Processando', 'Sucesso', 'Falha', 'Incerto']

export default function Impressoes() {
  const [pontoId, setPontoId] = useState('')
  const [status, setStatus] = useState('')
  const pontos = usePolling(api.pontos, 30000)
  const { dados, erro, recarregar } = usePolling(() => api.impressoes({ pontoId, status }), 4000, [pontoId, status])

  async function reenviar(id: string) {
    try { await api.reenviar(id); recarregar() } catch (e) { alert((e as Error).message) }
  }

  return (
    <>
      <div className="filtros">
        <select value={pontoId} onChange={(e) => setPontoId(e.target.value)}>
          <option value="">Todos os pontos</option>
          {pontos.dados?.map((p) => <option key={p.id} value={p.id}>{p.nome}</option>)}
        </select>
        <select value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">Todos os status</option>
          {STATUS.map((s) => <option key={s}>{s}</option>)}
        </select>
      </div>
      {erro && <p className="erro">{erro}</p>}
      <section className="painel">
        <table>
          <thead>
            <tr><th>Recebida</th><th>Ponto</th><th>Status</th><th>Cópias</th><th>Tentativas</th><th>Origem</th><th>Detalhe</th><th /></tr>
          </thead>
          <tbody>
            {dados?.map((i) => (
              <tr key={i.id}>
                <td>{dataHora(i.criadoEm)}</td>
                <td>{i.pontoNome}</td>
                <td><BadgeImpressao s={i.status} /></td>
                <td>{i.copias}</td>
                <td>{i.tentativas}</td>
                <td className="muted">{i.origem}</td>
                <td className="muted detalhe">
                  {i.erro ?? (i.concluidaEm ? `concluída ${dataHora(i.concluidaEm)}` : '')}
                  {i.status === 'Pendente' && i.tentativas > 0 && <div>próxima tentativa {dataHora(i.proximaTentativaEm)}</div>}
                </td>
                <td>
                  {(i.status === 'Falha' || i.status === 'Incerto' || i.status === 'Sucesso') &&
                    <button onClick={() => reenviar(i.id)}>Reenviar</button>}
                </td>
              </tr>
            ))}
            {dados?.length === 0 && <tr><td colSpan={8} className="muted">Nenhuma impressão encontrada.</td></tr>}
          </tbody>
        </table>
      </section>
    </>
  )
}
