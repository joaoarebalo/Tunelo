import { api, type Ponto } from '../api'
import type { Pagina } from '../App'
import { dataHora, descricaoEstado, estadoPonto, ha, ROTULO_ESTADO, usePolling } from '../util'
import Gauge from '../components/Gauge'

const ORDEM = { offline: 0, incomum: 1, alerta: 2, up: 3, revogado: 4 }

export default function Dashboard({ irPara }: { irPara: (p: Pagina) => void }) {
  const resumo = usePolling(api.resumo)
  const pontos = usePolling(api.pontos)
  const eventos = usePolling(() => api.eventos())

  const r = resumo.dados
  const taxa = r && r.impressoes24h > 0 ? (r.sucesso24h / r.impressoes24h) * 100 : null
  const ativos = (pontos.dados ?? []).filter((p) => !p.revogado)
    .sort((a, b) => ORDEM[estadoPonto(a)] - ORDEM[estadoPonto(b)] || a.nome.localeCompare(b.nome))
  const disponibilidade = r && r.pontosAtivos > 0 ? (r.pontosOnline / r.pontosAtivos) * 100 : null

  return (
    <div className="dash">
      <section className="painel mapa">
        <div className="painel-topo">
          <h3>Mapa de pontos</h3>
          <button className="link" onClick={() => irPara('pontos')}>gerenciar ›</button>
        </div>
        <div className="sensores">
          {ativos.map((p) => <Sensor key={p.id} p={p} />)}
          {pontos.dados && ativos.length === 0 && (
            <div className="vazio">
              Nenhum ponto cadastrado. <button className="link" onClick={() => irPara('pontos')}>Cadastrar o primeiro ponto ›</button>
            </div>
          )}
        </div>
      </section>

      <aside className="coluna">
        <section className="painel medidores">
          <Gauge valor={taxa} rotulo="Sucesso (24h)" />
          <Gauge valor={disponibilidade} rotulo="Pontos online" />
        </section>

        <section className="painel">
          <div className="painel-topo"><h3>Últimas 24 horas</h3></div>
          <table className="compacta">
            <tbody>
              <tr><td>Impressões recebidas</td><td className="num">{r?.impressoes24h ?? '…'}</td></tr>
              <tr><td>Impressas com sucesso</td><td className="num txt-up">{r?.sucesso24h ?? '…'}</td></tr>
              <tr><td>Falharam</td><td className={`num ${r?.falhas24h ? 'txt-offline' : ''}`}>{r?.falhas24h ?? '…'}</td></tr>
              <tr><td>Na fila agora</td><td className="num">{r?.pendentes ?? '…'}</td></tr>
              <tr><td>Incertas (conferir)</td><td className={`num ${r?.incertos ? 'txt-alerta' : ''}`}>{r?.incertos ?? '…'}</td></tr>
            </tbody>
          </table>
        </section>

        <section className="painel">
          <div className="painel-topo">
            <h3>Atividade recente</h3>
            <button className="link" onClick={() => irPara('logs')}>ver logs ›</button>
          </div>
          <ul className="eventos">
            {eventos.dados?.slice(0, 12).map((e) => (
              <li key={e.id} className={`ev-${e.nivel}`}>
                <span className="hora">{dataHora(e.criadoEm).split(' ')[1]}</span>
                <span>{e.mensagem}</span>
              </li>
            ))}
          </ul>
        </section>
      </aside>
    </div>
  )
}

/** Bloco colorido por ponto, no estilo dos "sensores" de monitores de rede. */
function Sensor({ p }: { p: Ponto }) {
  const e = estadoPonto(p)
  return (
    <div className={`sensor ${e}`} title={descricaoEstado(p)}>
      <div className="sensor-topo">
        <strong>{p.nome}</strong>
        <span className="sensor-estado">{ROTULO_ESTADO[e]}</span>
      </div>
      <div className="sensor-ip mono">{p.tunnelIp}:{p.porta}</div>
      <div className="sensor-desc">{descricaoEstado(p)}</div>
      <div className="sensor-rodape">
        {p.online ? `conectado ${ha(p.ultimaConexaoEm)}` : p.ultimaQuedaEm ? `caiu ${ha(p.ultimaQuedaEm)}` : 'nunca conectou'}
      </div>
    </div>
  )
}
