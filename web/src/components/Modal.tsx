import { useEffect } from 'react'

export default function Modal({ titulo, onFechar, largo, children }: {
  titulo: string
  onFechar: () => void
  largo?: boolean
  children: React.ReactNode
}) {
  useEffect(() => {
    const esc = (e: KeyboardEvent) => e.key === 'Escape' && onFechar()
    window.addEventListener('keydown', esc)
    return () => window.removeEventListener('keydown', esc)
  }, [onFechar])

  return (
    <div className="fundo" onMouseDown={onFechar}>
      <div className={`modal card ${largo ? 'largo' : ''}`} onMouseDown={(e) => e.stopPropagation()}>
        <div className="modal-topo">
          <h3>{titulo}</h3>
          <button className="fechar" onClick={onFechar} aria-label="Fechar">×</button>
        </div>
        {children}
      </div>
    </div>
  )
}
