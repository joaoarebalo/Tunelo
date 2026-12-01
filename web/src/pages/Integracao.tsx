const base = typeof location !== 'undefined' ? location.origin : 'https://seu-dominio'

export default function Integracao() {
  const curl = `curl -X POST ${base}/api/v1/impressoes \\
  -H "Authorization: Bearer SEU_TOKEN" \\
  -H "Content-Type: application/json" \\
  -d '{
    "ponto": "Cozinha Unidade Centro",
    "zpl": "^XA^FO50,50^A0N,40,40^FDOla, Tunelo!^FS^XZ",
    "copias": 2,
    "idempotencyKey": "pedido-123-etiqueta-1"
  }'`

  return (
    <div className="doc">
      <section className="painel">
        <h3>Mandar imprimir</h3>
        <p>Gere um token em <strong>Tokens de API</strong> e envie o ZPL para o ponto de destino (pelo nome ou pelo <code>pontoId</code>):</p>
        <pre>{curl}</pre>
        <p>A resposta é <code>202 Accepted</code> com o <code>id</code> do trabalho. Ele entra na fila e é entregue assim que o túnel do ponto estiver ativo.</p>
      </section>
      <section className="painel">
        <h3>Acompanhar</h3>
        <pre>{`curl ${base}/api/v1/impressoes/{id} -H "Authorization: Bearer SEU_TOKEN"`}</pre>
        <table>
          <thead><tr><th>Status</th><th>Significado</th></tr></thead>
          <tbody>
            <tr><td>Pendente</td><td>Na fila (aguardando o túnel ou a próxima tentativa)</td></tr>
            <tr><td>Processando</td><td>Enviando para a impressora</td></tr>
            <tr><td>Sucesso</td><td>Dados entregues por completo à impressora</td></tr>
            <tr><td>Falha</td><td>Não foi possível entregar após todas as tentativas (nada foi impresso)</td></tr>
            <tr><td>Incerto</td><td>A conexão caiu no meio do envio: pode ter impresso ou não. Não é reenviado automaticamente, para não duplicar etiquetas</td></tr>
          </tbody>
        </table>
      </section>
      <section className="painel">
        <h3>Boas práticas</h3>
        <ul>
          <li>Use <code>idempotencyKey</code>: se o seu sistema reenviar a mesma requisição, o Tunelo devolve o mesmo trabalho em vez de imprimir de novo.</li>
          <li>Use <code>copias</code> em vez de mandar a mesma etiqueta várias vezes: o Tunelo envia tudo em uma conexão só (<code>^PQ</code>).</li>
          <li>Liste os pontos disponíveis com <code>GET /api/v1/pontos</code>.</li>
        </ul>
      </section>
    </div>
  )
}
