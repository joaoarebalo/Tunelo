// Cliente da API do Tunelo (painel administrativo).

export type StatusImpressao = 'Pendente' | 'Processando' | 'Sucesso' | 'Falha' | 'Incerto'
export type StatusImpressora = 'Desconhecido' | 'Ok' | 'SemPapel' | 'Pausada' | 'CabecaAberta' | 'Inacessivel'

export interface Ponto {
  id: string
  nome: string
  usuario: string
  tunnelIp: string
  porta: number
  revogado: boolean
  online: boolean
  interface: string | null
  criadoEm: string
  ultimaConexaoEm: string | null
  ultimaQuedaEm: string | null
  statusImpressora: StatusImpressora
  statusImpressoraEm: string | null
}

export interface Credenciais {
  pontoId: string
  nome: string
  servidor: string
  usuario: string
  senha: string
  tunnelIp: string
  porta: number
  instrucoes: string[]
}

export interface Impressao {
  id: string
  pontoId: string
  pontoNome: string | null
  status: StatusImpressao
  copias: number
  tentativas: number
  erro: string | null
  origem: string | null
  criadoEm: string
  atualizadoEm: string
  concluidaEm: string | null
  proximaTentativaEm: string
}

export interface Evento {
  id: number
  criadoEm: string
  tipo: string
  nivel: 'info' | 'aviso' | 'erro'
  mensagem: string
  pontoId: string | null
  impressaoId: string | null
}

export interface Token {
  id: string
  nome: string
  prefixo: string
  criadoEm: string
  revogadoEm: string | null
  ultimoUsoEm: string | null
}

export interface Resumo {
  pontosAtivos: number
  pontosOnline: number
  pontosRevogados: number
  impressoes24h: number
  sucesso24h: number
  falhas24h: number
  incertos: number
  pendentes: number
}

export interface Usuario {
  id: string
  nome: string
  login: string
  criadoEm: string
  ultimoLoginEm: string | null
}

export interface Sessao {
  token: string
  expiraEm: string
  usuario: Usuario
}

const CHAVE = 'tunelo.sessao'
export const tokenSalvo = () => localStorage.getItem(CHAVE)
export const salvarToken = (t: string) => localStorage.setItem(CHAVE, t)
export const sair = () => localStorage.removeItem(CHAVE)

export class NaoAutorizado extends Error {}

async function req<T>(metodo: string, caminho: string, corpo?: unknown, token = tokenSalvo()): Promise<T> {
  const r = await fetch(caminho, {
    method: metodo,
    headers: {
      Authorization: `Bearer ${token ?? ''}`,
      ...(corpo !== undefined ? { 'Content-Type': 'application/json' } : {}),
    },
    body: corpo !== undefined ? JSON.stringify(corpo) : undefined,
  })
  if (r.status === 401) {
    const erro = await r.json().catch(() => null)
    throw new NaoAutorizado(erro?.erro ?? 'Sessão expirada')
  }
  if (r.status === 429) throw new Error('Muitas tentativas. Aguarde um minuto.')
  if (!r.ok) {
    const erro = await r.json().catch(() => null)
    throw new Error(erro?.erro ?? `Erro ${r.status}`)
  }
  return r.status === 204 ? (undefined as T) : r.json()
}

export const api = {
  // autenticação e primeiro acesso
  setupStatus: () => req<{ precisaSetup: boolean }>('GET', '/api/setup/status', undefined, null),
  setup: (d: { nome: string; login: string; senha: string; codigo: string }) => req<Sessao>('POST', '/api/setup', d, null),
  login: (login: string, senha: string) => req<Sessao>('POST', '/api/auth/login', { login, senha }, null),
  logout: () => req<void>('POST', '/api/auth/logout'),
  eu: () => req<Usuario>('GET', '/api/auth/eu'),
  trocarSenha: (senhaAtual: string, novaSenha: string) => req<void>('POST', '/api/auth/senha', { senhaAtual, novaSenha }),
  usuarios: () => req<Usuario[]>('GET', '/api/auth/usuarios'),
  criarUsuario: (d: { nome: string; login: string; senha: string }) => req<Usuario>('POST', '/api/auth/usuarios', d),
  removerUsuario: (id: string) => req<void>('DELETE', `/api/auth/usuarios/${id}`),

  // operação
  resumo: () => req<Resumo>('GET', '/api/admin/resumo'),
  pontos: () => req<Ponto[]>('GET', '/api/admin/pontos'),
  criarPonto: (nome: string) => req<Credenciais>('POST', '/api/admin/pontos', { nome }),
  credenciais: (id: string) => req<Credenciais>('GET', `/api/admin/pontos/${id}/credenciais`),
  revogar: (id: string) => req<Ponto>('POST', `/api/admin/pontos/${id}/revogar`),
  reativar: (id: string) => req<Credenciais>('POST', `/api/admin/pontos/${id}/reativar`),
  teste: (id: string) => req<Impressao>('POST', `/api/admin/pontos/${id}/teste`),
  acessoRoteador: (id: string, porta: number) =>
    req<{ portaPonte: number; caminho: string; destino: string }>('POST', `/api/admin/pontos/${id}/acesso-roteador`, { porta }),
  impressoes: (filtro: { pontoId?: string; status?: string } = {}) => {
    const q = new URLSearchParams(Object.entries(filtro).filter(([, v]) => v) as [string, string][])
    return req<Impressao[]>('GET', `/api/admin/impressoes?${q}`)
  },
  reenviar: (id: string) => req<Impressao>('POST', `/api/admin/impressoes/${id}/reenviar`),
  eventos: (filtro: { pontoId?: string; tipo?: string } = {}) => {
    const q = new URLSearchParams(Object.entries(filtro).filter(([, v]) => v) as [string, string][])
    return req<Evento[]>('GET', `/api/admin/eventos?${q}`)
  },
  tokens: () => req<Token[]>('GET', '/api/admin/tokens'),
  criarToken: (nome: string) => req<{ id: string; nome: string; token: string }>('POST', '/api/admin/tokens', { nome }),
  revogarToken: (id: string) => req<void>('DELETE', `/api/admin/tokens/${id}`),
}
