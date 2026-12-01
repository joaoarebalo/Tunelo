/** Medidor semicircular (0–100%), verde/amarelo/vermelho conforme o valor. */
export default function Gauge({ valor, rotulo }: { valor: number | null; rotulo: string }) {
  const v = valor === null ? 0 : Math.max(0, Math.min(100, valor))
  const cor = valor === null ? '#b8c2cc' : v >= 95 ? 'var(--up)' : v >= 80 ? 'var(--alerta)' : 'var(--offline)'
  // arco de 180°: comprimento = π·r
  const r = 52
  const comprimento = Math.PI * r
  return (
    <div className="gauge">
      <svg viewBox="0 0 120 70" role="img" aria-label={`${rotulo}: ${valor === null ? 'sem dados' : `${v.toFixed(0)}%`}`}>
        <path d="M8 62 A52 52 0 0 1 112 62" fill="none" stroke="#e3e8ee" strokeWidth="12" strokeLinecap="round" />
        <path d="M8 62 A52 52 0 0 1 112 62" fill="none" stroke={cor} strokeWidth="12" strokeLinecap="round"
          strokeDasharray={`${(v / 100) * comprimento} ${comprimento}`} />
        <text x="60" y="58" textAnchor="middle" className="gauge-valor">{valor === null ? '—' : `${v.toFixed(0)}%`}</text>
      </svg>
      <span>{rotulo}</span>
    </div>
  )
}
