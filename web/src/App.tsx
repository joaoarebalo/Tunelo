import { useEffect, useState } from 'react'
import { api, NaoAutorizado, sair, salvarToken, tokenSalvo, type Usuario } from './api'
import { contarEstados, usePolling, type Estado } from './util'
import Dashboard from './pages/Dashboard'
import Pontos from './pages/Pontos'
import Alarmes from './pages/Alarmes'
import Impressoes from './pages/Impressoes'
import Logs from './pages/Logs'
import Tokens from './pages/Tokens'
import Usuarios from './pages/Usuarios'
import Integracao from './pages/Integracao'

const PAGINAS = {
  inicio: { titulo: 'Início', comp: Dashboard },
  pontos: { titulo: 'Pontos', comp: Pontos },
  alarmes: { titulo: 'Alarmes', comp: Alarmes },
  impressoes: { titulo: 'Impressões', comp: Impressoes },
  logs: { titulo: 'Logs', comp: Logs },
  tokens: { titulo: 'Tokens de API', comp: Tokens },
  integracao: { titulo: 'Integração', comp: Integracao },
  usuarios: { titulo: 'Usuários', comp: Usuarios },
} as const
export type Pagina = keyof typeof PAGINAS

type Fase = 'carregando' | 'setup' | 'login' | 'logado'

export default function App() {
  const [fase, setFase] = useState<Fase>('carregando')
  const [usuario, setUsuario] = useState<Usuario | null>(null)

  useEffect(() => {
    (async () => {
      try {
        const { precisaSetup } = await api.setupStatus()
        if (precisaSetup) return setFase('setup')
        if (!tokenSalvo()) return setFase('login')
        setUsuario(await api.eu())
        setFase('logado')
      } catch {
        setFase('login')
      }
    })()
  }, [])

  // Sessão expirada durante o uso: volta para o login
  useEffect(() => {
    const h = (e: PromiseRejectionEvent) => { if (e.reason instanceof NaoAutorizado) { sair(); setFase('login') } }
    window.addEventListener('unhandledrejection', h)
    return () => window.removeEventListener('unhandledrejection', h)
  }, [])

  function entrou(token: string, u: Usuario) {
    salvarToken(token)
    setUsuario(u)
    setFase('logado')
  }

  async function sairDoPainel() {
    await api.logout().catch(() => {})
    sair()
    setFase('login')
  }

  if (fase === 'carregando') return null
  if (fase === 'setup') return <PrimeiroAcesso onOk={entrou} />
  if (fase === 'login') return <Login onOk={entrou} />
  return <Painel usuario={usuario!} onSair={sairDoPainel} />
}

function Painel({ usuario, onSair }: { usuario: Usuario; onSair: () => void }) {
  const inicial = location.hash.slice(1) as Pagina
  const [pagina, setPagina] = useState<Pagina>(inicial in PAGINAS ? inicial : 'inicio')
  useEffect(() => { location.hash = pagina }, [pagina])

  const pontos = usePolling(api.pontos, 5000)
  const resumo = usePolling(api.resumo, 5000)
  const c = contarEstados(pontos.dados)
  const problemas = c.offline + c.alerta + c.incomum + (resumo.dados?.incertos ?? 0)

  const Atual: React.ComponentType<{ irPara: (p: Pagina) => void }> = PAGINAS[pagina].comp
  return (
    <div className="app">
      <header className="topo">
        <div className="marca">
          <img src="/favicon.svg" alt="" />
          <strong>Tunelo</strong>
        </div>
        <nav>
          {(Object.keys(PAGINAS) as Pagina[]).map((p) => (
            <button key={p} className={p === pagina ? 'ativo' : ''} onClick={() => setPagina(p)}>
              {PAGINAS[p].titulo}
              {p === 'alarmes' && problemas > 0 && <span className="contador">{problemas}</span>}
            </button>
          ))}
        </nav>
        <div className="conta">
          <span>{usuario.nome}</span>
          <button onClick={onSair}>Sair</button>
        </div>
      </header>

      <div className="barra-status">
        <Contador estado="up" n={c.up} rotulo="Online" onClick={() => setPagina('pontos')} />
        <Contador estado="alerta" n={c.alerta} rotulo="Alerta" onClick={() => setPagina('alarmes')} />
        <Contador estado="incomum" n={c.incomum} rotulo="Incomum" onClick={() => setPagina('alarmes')} />
        <Contador estado="offline" n={c.offline} rotulo="Offline" onClick={() => setPagina('alarmes')} />
        <Contador estado="revogado" n={c.revogado} rotulo="Revogados" onClick={() => setPagina('pontos')} />
        <span className="separador" />
        <span className="info">Fila: <b>{resumo.dados?.pendentes ?? '…'}</b></span>
        <span className="info">Incertos: <b className={resumo.dados?.incertos ? 'txt-alerta' : ''}>{resumo.dados?.incertos ?? '…'}</b></span>
        <span className="info">Impressões 24h: <b>{resumo.dados?.impressoes24h ?? '…'}</b></span>
      </div>

      <main>
        <div className="trilha">Tunelo <span>›</span> {PAGINAS[pagina].titulo}</div>
        <Atual irPara={setPagina} />
      </main>
    </div>
  )
}

function Contador({ estado, n, rotulo, onClick }: { estado: Estado; n: number; rotulo: string; onClick: () => void }) {
  return (
    <button className={`contador-status ${estado} ${n === 0 ? 'zero' : ''}`} onClick={onClick} title={rotulo}>
      <b>{n}</b> {rotulo}
    </button>
  )
}

// ---------------- telas de acesso ----------------

function Tela({ titulo, subtitulo, children }: { titulo: string; subtitulo: string; children: React.ReactNode }) {
  return (
    <div className="acesso">
      <div className="acesso-caixa">
        <div className="acesso-topo">
          <img src="/favicon.svg" alt="" />
          <div>
            <strong>Tunelo</strong>
            <span>impressão remota sem computador local</span>
          </div>
        </div>
        <div className="acesso-corpo">
          <h2>{titulo}</h2>
          <p className="muted">{subtitulo}</p>
          {children}
        </div>
      </div>
    </div>
  )
}

function Login({ onOk }: { onOk: (token: string, u: Usuario) => void }) {
  const [login, setLogin] = useState('')
  const [senha, setSenha] = useState('')
  const [erro, setErro] = useState('')
  const [enviando, setEnviando] = useState(false)

  async function entrar(e: React.FormEvent) {
    e.preventDefault()
    setEnviando(true); setErro('')
    try {
      const s = await api.login(login, senha)
      onOk(s.token, s.usuario)
    } catch (err) {
      setErro((err as Error).message)
    } finally { setEnviando(false) }
  }

  return (
    <Tela titulo="Entrar" subtitulo="Acesse o painel de monitoramento dos pontos de impressão.">
      <form onSubmit={entrar}>
        <label>Login<input value={login} onChange={(e) => setLogin(e.target.value)} autoFocus autoComplete="username" /></label>
        <label>Senha<input type="password" value={senha} onChange={(e) => setSenha(e.target.value)} autoComplete="current-password" /></label>
        {erro && <p className="erro">{erro}</p>}
        <button className="primario largo" disabled={!login || !senha || enviando}>{enviando ? 'Entrando…' : 'Entrar'}</button>
      </form>
    </Tela>
  )
}

function PrimeiroAcesso({ onOk }: { onOk: (token: string, u: Usuario) => void }) {
  const [f, setF] = useState({ nome: '', login: '', senha: '', confirmar: '', codigo: '' })
  const [erro, setErro] = useState('')
  const [enviando, setEnviando] = useState(false)
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement>) => setF({ ...f, [k]: e.target.value })

  async function criar(e: React.FormEvent) {
    e.preventDefault()
    if (f.senha !== f.confirmar) return setErro('As senhas não conferem.')
    setEnviando(true); setErro('')
    try {
      const s = await api.setup({ nome: f.nome, login: f.login, senha: f.senha, codigo: f.codigo })
      onOk(s.token, s.usuario)
    } catch (err) {
      setErro((err as Error).message)
    } finally { setEnviando(false) }
  }

  return (
    <Tela titulo="Primeiro acesso" subtitulo="Crie a conta de administrador. Isso só acontece uma vez, logo depois da instalação.">
      <form onSubmit={criar}>
        <label>Código de instalação
          <input value={f.codigo} onChange={set('codigo')} autoFocus placeholder="XXXX-XXXX-XXXX" className="mono" />
          <small className="muted">Aparece no log do servidor: <code>docker compose logs api</code></small>
        </label>
        <label>Seu nome<input value={f.nome} onChange={set('nome')} /></label>
        <label>Login<input value={f.login} onChange={set('login')} autoComplete="username" /></label>
        <div className="duas">
          <label>Senha<input type="password" value={f.senha} onChange={set('senha')} autoComplete="new-password" /></label>
          <label>Confirmar<input type="password" value={f.confirmar} onChange={set('confirmar')} autoComplete="new-password" /></label>
        </div>
        <small className="muted">Mínimo de 10 caracteres.</small>
        {erro && <p className="erro">{erro}</p>}
        <button className="primario largo" disabled={enviando || !f.codigo || !f.nome || !f.login || !f.senha}>
          {enviando ? 'Criando…' : 'Criar administrador e entrar'}
        </button>
      </form>
    </Tela>
  )
}
