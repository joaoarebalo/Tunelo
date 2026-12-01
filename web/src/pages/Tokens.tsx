import { useState } from 'react'
import { api } from '../api'
import { dataHora, ha, usePolling } from '../util'
import Modal from '../components/Modal'

export default function Tokens() {
  const { dados, erro, recarregar } = usePolling(api.tokens, 15000)
  const [nome, setNome] = useState('')
  const [criado, setCriado] = useState<{ nome: string; token: string } | null>(null)

  async function criar(e: React.FormEvent) {
    e.preventDefault()
    try {
      setCriado(await api.criarToken(nome))
      setNome('')
      recarregar()
    } catch (err) { alert((err as Error).message) }
  }

  async function revogar(id: string, n: string) {
    if (!confirm(`Revogar o token "${n}"? O sistema que usa esse token para de conseguir imprimir.`)) return
    await api.revogarToken(id)
    recarregar()
  }

  return (
    <>
      <p className="muted">Cada sistema que manda imprimir (ERP, WMS, app...) usa um token próprio. Revogue quando não for mais usado.</p>
      <form className="filtros" onSubmit={criar}>
        <input value={nome} onChange={(e) => setNome(e.target.value)} placeholder="Nome do sistema (ex.: ERP)" />
        <button className="primario" disabled={!nome.trim()}>Gerar token</button>
      </form>
      {erro && <p className="erro">{erro}</p>}
      <section className="painel">
        <table>
          <thead><tr><th>Nome</th><th>Prefixo</th><th>Criado</th><th>Último uso</th><th>Situação</th><th /></tr></thead>
          <tbody>
            {dados?.map((t) => (
              <tr key={t.id} className={t.revogadoEm ? 'apagado' : ''}>
                <td><strong>{t.nome}</strong></td>
                <td className="mono">{t.prefixo}…</td>
                <td>{dataHora(t.criadoEm)}</td>
                <td>{ha(t.ultimoUsoEm)}</td>
                <td>{t.revogadoEm ? <span className="badge cinza">Revogado</span> : <span className="badge verde">Ativo</span>}</td>
                <td>{!t.revogadoEm && <button className="perigo" onClick={() => revogar(t.id, t.nome)}>Revogar</button>}</td>
              </tr>
            ))}
            {dados?.length === 0 && <tr><td colSpan={6} className="muted">Nenhum token criado.</td></tr>}
          </tbody>
        </table>
      </section>

      {criado && (
        <Modal titulo={`Token "${criado.nome}"`} onFechar={() => setCriado(null)}>
          <p>Copie agora: <strong>este token não será mostrado de novo.</strong></p>
          <code className="bloco" onClick={() => navigator.clipboard?.writeText(criado.token)} title="Clique para copiar">{criado.token}</code>
          <div className="rodape"><button className="primario" onClick={() => setCriado(null)}>Copiei</button></div>
        </Modal>
      )}
    </>
  )
}
