import { useState } from 'react'
import { api, type Credenciais, type Ponto } from '../api'
import { BadgeEstado, BadgeImpressora, descricaoEstado, ha, usePolling } from '../util'
import Modal from '../components/Modal'

export default function Pontos() {
  const { dados, erro, recarregar } = usePolling(api.pontos)
  const [novo, setNovo] = useState(false)
  const [credenciais, setCredenciais] = useState<Credenciais | null>(null)
  const [aviso, setAviso] = useState('')
  const [acesso, setAcesso] = useState<Ponto | null>(null)

  async function acao(fn: () => Promise<unknown>, msg?: string) {
    try {
      const r = await fn()
      if (r && typeof r === 'object' && 'senha' in r) setCredenciais(r as Credenciais)
      if (msg) setAviso(msg)
      recarregar()
    } catch (e) {
      setAviso((e as Error).message)
    }
  }

  function revogar(p: Ponto) {
    if (confirm(`Revogar "${p.nome}"? O roteador perde o acesso na hora e a sessão ativa é derrubada.`))
      acao(() => api.revogar(p.id), `"${p.nome}" revogado.`)
  }

  return (
    <>
      <div className="barra">
        <p className="muted">Cada ponto é um roteador dedicado com uma impressora. Ele disca L2TP para esta VPS e recebe um IP fixo no túnel.</p>
        <button className="primario" onClick={() => setNovo(true)}>+ Novo ponto</button>
      </div>
      {erro && <p className="erro">{erro}</p>}
      {aviso && <p className="aviso" onClick={() => setAviso('')}>{aviso}</p>}

      <section className="painel">
        <table>
          <thead>
            <tr><th>Estado</th><th>Ponto</th><th>Usuário L2TP</th><th>IP no túnel</th><th>Impressora</th><th>Última conexão</th><th /></tr>
          </thead>
          <tbody>
            {dados?.map((p) => (
              <tr key={p.id} className={p.revogado ? 'apagado' : ''}>
                <td><BadgeEstado p={p} /></td>
                <td><strong>{p.nome}</strong><div className="muted pequeno">{descricaoEstado(p)}</div></td>
                <td className="mono">{p.usuario}</td>
                <td className="mono">{p.tunnelIp}:{p.porta}</td>
                <td><BadgeImpressora s={p.statusImpressora} /></td>
                <td>{ha(p.online ? p.ultimaConexaoEm : p.ultimaQuedaEm ?? p.ultimaConexaoEm)}</td>
                <td className="acoes">
                  {p.revogado ? (
                    <button onClick={() => acao(() => api.reativar(p.id), `"${p.nome}" reativado com senha nova.`)}>Reativar</button>
                  ) : (
                    <>
                      <button onClick={() => acao(() => api.teste(p.id), `Etiqueta de teste enviada para "${p.nome}".`)}>Imprimir teste</button>
                      <button disabled={!p.online} title={p.online ? 'Abrir o painel web do roteador pelo túnel' : 'O túnel precisa estar online'}
                        onClick={() => setAcesso(p)}>Acessar roteador</button>
                      <button onClick={() => acao(() => api.credenciais(p.id))}>Configurar roteador</button>
                      <button className="perigo" onClick={() => revogar(p)}>Revogar</button>
                    </>
                  )}
                </td>
              </tr>
            ))}
            {dados?.length === 0 && <tr><td colSpan={7} className="muted">Nenhum ponto ainda. Clique em "Novo ponto".</td></tr>}
          </tbody>
        </table>
      </section>

      {novo && <NovoPonto onFechar={() => setNovo(false)} onCriado={(c) => { setNovo(false); setCredenciais(c); recarregar() }} />}
      {credenciais && <ModalCredenciais c={credenciais} onFechar={() => setCredenciais(null)} />}
      {acesso && <AcessoRoteador p={acesso} onFechar={() => setAcesso(null)} />}
    </>
  )
}

function NovoPonto({ onFechar, onCriado }: { onFechar: () => void; onCriado: (c: Credenciais) => void }) {
  const [nome, setNome] = useState('')
  const [erro, setErro] = useState('')
  async function salvar(e: React.FormEvent) {
    e.preventDefault()
    try { onCriado(await api.criarPonto(nome)) } catch (err) { setErro((err as Error).message) }
  }
  return (
    <Modal titulo="Novo ponto" onFechar={onFechar}>
      <form onSubmit={salvar}>
        <label>Nome do ponto
          <input value={nome} onChange={(e) => setNome(e.target.value)} autoFocus placeholder="Ex.: Cozinha Unidade Centro" />
        </label>
        {erro && <p className="erro">{erro}</p>}
        <div className="rodape">
          <button type="button" onClick={onFechar}>Cancelar</button>
          <button className="primario" disabled={!nome.trim()}>Criar e gerar credenciais</button>
        </div>
      </form>
    </Modal>
  )
}

function ModalCredenciais({ c, onFechar }: { c: Credenciais; onFechar: () => void }) {
  const copiar = (t: string) => navigator.clipboard?.writeText(t)
  return (
    <Modal titulo={`Configurar roteador · ${c.nome}`} onFechar={onFechar} largo>
      <div className="credenciais">
        {[
          ['Servidor L2TP', c.servidor],
          ['Usuário', c.usuario],
          ['Senha', c.senha],
          ['IP fixo no túnel', `${c.tunnelIp} (porta ${c.porta})`],
        ].map(([k, v]) => (
          <div key={k}>
            <span className="muted">{k}</span>
            <code onClick={() => copiar(v)} title="Clique para copiar">{v}</code>
          </div>
        ))}
      </div>
      <p className="muted">{c.instrucoes[0]}</p>
      <ol className="passos">
        {c.instrucoes.slice(1).map((i) => <li key={i}>{i.replace(/^\d+\.\s*/, '')}</li>)}
      </ol>
      <p className="muted">A senha fica guardada no servidor; dá pra abrir esta tela de novo em "Configurar roteador".</p>
      <div className="rodape"><button className="primario" onClick={onFechar}>Pronto</button></div>
    </Modal>
  )
}

const CHAVE_PORTA = 'tunelo.portaRoteador'

/** Abre a "ponte" até o painel web do roteador do ponto, numa aba nova. */
function AcessoRoteador({ p, onFechar }: { p: Ponto; onFechar: () => void }) {
  const [porta, setPorta] = useState(() => localStorage.getItem(CHAVE_PORTA) ?? '80')
  const [erro, setErro] = useState('')
  const [abrindo, setAbrindo] = useState(false)

  async function abrir(e: React.FormEvent) {
    e.preventDefault()
    // abre a aba já no clique (senão o navegador bloqueia o pop-up depois do await)
    const aba = window.open('about:blank', '_blank')
    setAbrindo(true); setErro('')
    try {
      const r = await api.acessoRoteador(p.id, Number(porta))
      localStorage.setItem(CHAVE_PORTA, porta)
      const url = `${location.protocol}//${location.hostname}:${r.portaPonte}${r.caminho}`
      if (aba) aba.location.href = url
      else window.location.href = url
      onFechar()
    } catch (err) {
      aba?.close()
      setErro((err as Error).message)
    } finally { setAbrindo(false) }
  }

  return (
    <Modal titulo={`Acessar roteador · ${p.nome}`} onFechar={onFechar}>
      <form onSubmit={abrir}>
        <p className="muted">
          O Tunelo abre uma ponte pelo túnel VPN até o painel web do roteador ({p.tunnelIp}), sem instalar nada no seu
          computador. O roteador precisa estar com o <b>gerenciamento remoto</b> ativo nessa porta.
        </p>
        <label>Porta do painel do roteador
          <input type="number" min={1} max={65535} value={porta} onChange={(e) => setPorta(e.target.value)} autoFocus />
          <small className="muted">TP-Link costuma usar 80 ou a porta configurada em "Gerenciamento remoto" (ex.: 8888).</small>
        </label>
        {erro && <p className="erro">{erro}</p>}
        <p className="muted pequeno">O link é de uso único e a sessão encerra após 30 minutos sem uso. O acesso fica registrado nos logs.</p>
        <div className="rodape">
          <button type="button" onClick={onFechar}>Cancelar</button>
          <button className="primario" disabled={abrindo || !porta}>{abrindo ? 'Abrindo…' : 'Abrir em nova aba'}</button>
        </div>
      </form>
    </Modal>
  )
}
