'use client'

import { useEffect, useState } from 'react'
import { Check, Copy, KeyRound } from 'lucide-react'
import { useAuth } from '@/contexts/AuthContext'
import { adminApi, type ApiKeySummary, type CreatedApiKey } from '@/lib/adminApi'

function formatDate(value: string | null): string {
  return value ? new Date(value).toLocaleString('es-ES', { dateStyle: 'short', timeStyle: 'short' }) : '--'
}

/** Mensaje legible a partir del error de apiFetch ("API 400: {"error":"..."}"). */
function errorMessage(err: unknown, fallback: string): string {
  if (!(err instanceof Error)) return fallback
  const match = err.message.match(/"error"\s*:\s*"([^"]+)"/)
  return match ? match[1] : err.message || fallback
}

function CreateKeyModal({
  businessId,
  onClose,
  onCreated,
}: {
  businessId: string
  onClose: () => void
  onCreated: (key: CreatedApiKey) => void
}) {
  const { token } = useAuth()
  const [name, setName] = useState('')
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState('')

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    if (!token) return
    setError('')
    setLoading(true)
    try {
      onCreated(await adminApi.createApiKey(token, businessId, name.trim()))
    } catch (err) {
      setError(errorMessage(err, 'No se pudo crear la clave'))
      setLoading(false)
    }
  }

  return (
    <div className='fixed inset-0 bg-black/60 backdrop-blur-sm flex items-center justify-center z-50 px-4'>
      <div className='bg-white border border-[#E7E5E4] rounded-3xl p-8 w-full max-w-md shadow-2xl'>
        <h2 className='text-xl font-extrabold text-[#111827] mb-5 tracking-tight'>Nueva clave de API</h2>
        {error && <div className='bg-red-50 border border-red-200 text-red-700 text-sm px-3.5 py-2.5 rounded-xl mb-4'>{error}</div>}
        <form onSubmit={handleSubmit} className='space-y-4'>
          <div>
            <label className='block text-xs font-semibold uppercase tracking-wider text-[#78716C] mb-1.5'>Nombre (ej: Servidor producción)</label>
            <input
              required
              maxLength={100}
              autoFocus
              value={name}
              onChange={e => setName(e.target.value)}
              className='w-full bg-[#FBFBF9] border border-[#E7E5E4] rounded-xl px-4 py-2.5 text-sm text-[#111827] focus:outline-none focus:border-[#18181B]'
              placeholder='Servidor producción'
            />
          </div>
          <div className='flex gap-3 pt-2'>
            <button type='button' onClick={onClose} className='flex-1 py-2.5 rounded-xl border border-[#E7E5E4] text-[#78716C] hover:text-[#111827] hover:bg-[#F3EFE6] text-sm font-semibold transition-colors'>Cancelar</button>
            <button type='submit' disabled={loading || !name.trim()} className='flex-1 py-2.5 rounded-xl bg-[#18181B] hover:bg-[#27272A] text-white font-bold disabled:opacity-50 text-sm transition-colors shadow-sm'>{loading ? 'Creando...' : 'Crear clave'}</button>
          </div>
        </form>
      </div>
    </div>
  )
}

function NewKeyModal({ created, onClose }: { created: CreatedApiKey; onClose: () => void }) {
  const [copied, setCopied] = useState(false)

  async function copy() {
    try {
      await navigator.clipboard.writeText(created.key)
      setCopied(true)
      setTimeout(() => setCopied(false), 2000)
    } catch {
      // Sin permiso de portapapeles: la clave sigue visible para copiarla a mano
    }
  }

  return (
    <div className='fixed inset-0 bg-black/60 backdrop-blur-sm flex items-center justify-center z-50 px-4'>
      <div className='bg-white border border-[#E7E5E4] rounded-3xl p-8 w-full max-w-lg shadow-2xl'>
        <h2 className='text-xl font-extrabold text-[#111827] mb-1 tracking-tight'>Clave creada</h2>
        <p className='text-sm text-[#78716C] mb-4'>«{created.name}»</p>
        <div className='bg-amber-50 border border-amber-200 text-amber-900 text-sm px-3.5 py-2.5 rounded-xl mb-4'>
          Copia la clave ahora: <strong>no se volverá a mostrar</strong>. Guárdala solo en el servidor que la va a usar, nunca en el móvil ni en el front.
        </div>
        <div className='flex items-stretch gap-2'>
          <code
            data-testid='new-api-key'
            className='flex-1 min-w-0 break-all text-xs bg-[#F3EFE6] border border-[#E5DFD3] px-3 py-2.5 rounded-xl text-[#18181B] font-mono font-bold select-all'
          >
            {created.key}
          </code>
          <button
            onClick={copy}
            className='inline-flex items-center gap-1.5 text-xs bg-[#FBFBF9] hover:bg-[#F3EFE6] border border-[#E7E5E4] text-[#111827] px-3 rounded-xl font-bold transition-colors'
          >
            {copied ? <Check size={14} className='text-green-700' /> : <Copy size={14} />}
            <span>{copied ? 'Copiada' : 'Copiar'}</span>
          </button>
        </div>
        <button onClick={onClose} className='mt-6 w-full py-2.5 rounded-xl bg-[#18181B] hover:bg-[#27272A] text-white font-bold text-sm transition-colors shadow-sm'>
          Ya la he guardado
        </button>
      </div>
    </div>
  )
}

export function ApiKeysSection({ businessId }: { businessId: string }) {
  const { token } = useAuth()
  const [keys, setKeys] = useState<ApiKeySummary[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [showCreate, setShowCreate] = useState(false)
  const [created, setCreated] = useState<CreatedApiKey | null>(null)
  const [revoking, setRevoking] = useState<string | null>(null)

  useEffect(() => {
    if (!token) return
    adminApi.getApiKeys(token, businessId)
      .then(setKeys)
      .catch(err => setError(errorMessage(err, 'No se pudieron cargar las claves')))
      .finally(() => setLoading(false))
  }, [token, businessId])

  async function handleRevoke(key: ApiKeySummary) {
    if (!token) return
    if (!window.confirm(`¿Revocar la clave «${key.name}» (${key.prefix}…)? Dejará de funcionar de inmediato y no se puede deshacer.`)) return
    setRevoking(key.id)
    try {
      const res = await adminApi.revokeApiKey(token, key.id)
      setKeys(prev => prev.map(k => (k.id === key.id ? { ...k, revokedAt: res.revokedAt ?? new Date().toISOString() } : k)))
    } catch (err) {
      setError(errorMessage(err, 'No se pudo revocar la clave'))
    } finally {
      setRevoking(null)
    }
  }

  function handleCreated(key: CreatedApiKey) {
    setShowCreate(false)
    setCreated(key)
    setKeys(prev => [{ id: key.id, name: key.name, prefix: key.prefix, createdAt: key.createdAt, lastUsedAt: null, revokedAt: null }, ...prev])
  }

  return (
    <section className='mt-10'>
      <div className='flex items-center justify-between mb-4'>
        <div>
          <h2 className='text-xl font-extrabold text-[#111827] tracking-tight'>Claves de API</h2>
          <p className='text-sm text-[#78716C] mt-0.5'>Para integraciones servidor a servidor (cabecera <code className='font-mono text-xs'>X-Api-Key</code>).</p>
        </div>
        <button onClick={() => setShowCreate(true)} className='bg-[#18181B] hover:bg-[#27272A] text-white font-bold px-4 py-2.5 rounded-xl text-sm transition-colors shadow-sm cursor-pointer'>+ Nueva clave</button>
      </div>
      {error && <div className='bg-red-50 border border-red-200 text-red-700 text-sm px-4 py-3 rounded-xl mb-4'>{error}</div>}
      <div className='bg-white border border-[#E7E5E4] rounded-2xl overflow-hidden shadow-xs'>
        <table className='w-full text-sm'>
          <thead>
            <tr className='border-b border-[#E7E5E4] bg-[#FBFBF9] text-[#78716C] text-xs uppercase tracking-wider font-semibold'>
              <th className='text-left px-5 py-3.5'>Nombre</th>
              <th className='text-left px-4 py-3.5'>Prefijo</th>
              <th className='text-left px-4 py-3.5'>Creada</th>
              <th className='text-left px-4 py-3.5'>Último uso</th>
              <th className='text-center px-4 py-3.5'>Estado</th>
              <th className='px-4 py-3.5 text-right'>Acciones</th>
            </tr>
          </thead>
          <tbody>
            {loading && <tr><td colSpan={6} className='text-center py-10 text-[#78716C]'>Cargando...</td></tr>}
            {!loading && keys.length === 0 && <tr><td colSpan={6} className='text-center py-10 text-[#78716C]'>Sin claves. Crea la primera para conectar un servidor externo.</td></tr>}
            {keys.map(k => {
              const revoked = k.revokedAt !== null
              return (
                <tr key={k.id} className='border-b border-[#E7E5E4] last:border-b-0 hover:bg-[#F3EFE6]/40 transition-colors'>
                  <td className='px-5 py-3.5'>
                    <p className={revoked ? 'font-bold text-[#A8A29E] text-sm line-through' : 'font-bold text-[#111827] text-sm'}>{k.name}</p>
                  </td>
                  <td className='px-4 py-3.5'>
                    <code className='inline-flex items-center gap-1.5 text-xs bg-[#F3EFE6] border border-[#E5DFD3] px-2.5 py-1 rounded-lg text-[#18181B] font-mono font-bold'>
                      <KeyRound size={11} className='text-[#B45309]' />{k.prefix}…
                    </code>
                  </td>
                  <td className='px-4 py-3.5 text-xs text-[#78716C] font-medium'>{formatDate(k.createdAt)}</td>
                  <td className='px-4 py-3.5 text-xs text-[#78716C] font-medium'>{formatDate(k.lastUsedAt)}</td>
                  <td className='px-4 py-3.5 text-center'>
                    <span className={revoked ? 'text-xs font-bold px-2.5 py-1 rounded-full bg-red-50 text-red-700 border border-red-200' : 'text-xs font-bold px-2.5 py-1 rounded-full bg-green-50 text-green-700 border border-green-200'}>
                      {revoked ? 'Revocada' : 'Activa'}
                    </span>
                  </td>
                  <td className='px-4 py-3.5 text-right'>
                    {revoked ? (
                      <span className='text-xs text-[#A8A29E]' title={formatDate(k.revokedAt)}>{formatDate(k.revokedAt)}</span>
                    ) : (
                      <button
                        onClick={() => handleRevoke(k)}
                        disabled={revoking === k.id}
                        className='text-xs bg-[#FBFBF9] hover:bg-red-50 border border-[#E7E5E4] hover:border-red-200 text-red-700 px-2.5 py-1.5 rounded-lg transition-colors font-bold disabled:opacity-50'
                      >
                        {revoking === k.id ? 'Revocando...' : 'Revocar'}
                      </button>
                    )}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {showCreate && <CreateKeyModal businessId={businessId} onClose={() => setShowCreate(false)} onCreated={handleCreated} />}
      {created && <NewKeyModal created={created} onClose={() => setCreated(null)} />}
    </section>
  )
}
