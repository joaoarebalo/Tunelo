import { useState } from 'react'
import { api } from '../api'
import { dataHora, ha, usePolling } from '../util'

export default function Usuarios() {
  const { dados, erro, recarregar } = usePolling(api.usuarios, 30000)
  const [novo, setNovo] = useState({ nome: '', login: '', senha: '' })
  const [senha, setSenha] = useState({ atual: '', nova: '' })
  const [msg, setMsg] = useState('')

  async function criar(e: React.FormEvent) {
    e.preventDefault()
    try {
      await api.criarUsuario(novo)
      setNovo({ nome: '', login: '', senha: '' })
      setMsg('Administrador criado.')
      recarregar()
    } catch (err) { setMsg((err as Error).message) }
  }

  async function remover(id: string, login: string) {
    if (!confirm(`Remover o administrador "${login}"?`)) return
    try { await api.removerUsuario(id); recarregar() } catch (err) { setMsg((err as Error).message) }
  }

  async function trocar(e: React.FormEvent) {
    e.preventDefault()
    try {
      await api.trocarSenha(senha.atual, senha.nova)
      setSenha({ atual: '', nova: '' })
      setMsg('Senha alterada. As outras sessões foram encerradas.')
    } catch (err) { setMsg((err as Error).message) }
  }

  return (
    <>
      {msg && <p className="aviso" onClick={() => setMsg('')}>{msg}</p>}
      {erro && <p className="erro">{erro}</p>}
      <section className="painel">
        <div className="painel-topo"><h3>Administradores</h3></div>
        <table>
          <thead><tr><th>Nome</th><th>Login</th><th>Criado</th><th>Último login</th><th /></tr></thead>
          <tbody>
            {dados?.map((u) => (
              <tr key={u.id}>
                <td><strong>{u.nome}</strong></td>
                <td className="mono">{u.login}</td>
                <td>{dataHora(u.criadoEm)}</td>
                <td>{ha(u.ultimoLoginEm)}</td>
                <td><button className="perigo" onClick={() => remover(u.id, u.login)}>Remover</button></td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>

      <div className="duas-colunas">
        <section className="painel">
          <div className="painel-topo"><h3>Novo administrador</h3></div>
          <form onSubmit={criar}>
            <label>Nome<input value={novo.nome} onChange={(e) => setNovo({ ...novo, nome: e.target.value })} /></label>
            <label>Login<input value={novo.login} onChange={(e) => setNovo({ ...novo, login: e.target.value })} /></label>
            <label>Senha (mín. 10)<input type="password" value={novo.senha} onChange={(e) => setNovo({ ...novo, senha: e.target.value })} /></label>
            <button className="primario" disabled={!novo.nome || !novo.login || novo.senha.length < 10}>Criar</button>
          </form>
        </section>
        <section className="painel">
          <div className="painel-topo"><h3>Trocar minha senha</h3></div>
          <form onSubmit={trocar}>
            <label>Senha atual<input type="password" value={senha.atual} onChange={(e) => setSenha({ ...senha, atual: e.target.value })} /></label>
            <label>Nova senha (mín. 10)<input type="password" value={senha.nova} onChange={(e) => setSenha({ ...senha, nova: e.target.value })} /></label>
            <button className="primario" disabled={!senha.atual || senha.nova.length < 10}>Trocar senha</button>
          </form>
        </section>
      </div>
    </>
  )
}
