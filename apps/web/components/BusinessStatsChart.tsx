'use client'

import { useState } from 'react'
import { DailyStat, DeviceStatSummary } from '@/lib/clientApi'
import {
  BarChart3,
  Smartphone,
  QrCode,
  Calendar,
  Layers,
  Sparkles,
  Info,
} from 'lucide-react'

interface BusinessStatsChartProps {
  daily: DailyStat[]
  byDevice?: DeviceStatSummary[]
  rangeDays: number
  onChangeRange: (days: number) => void
  loading?: boolean
}

export function BusinessStatsChart({
  daily = [],
  byDevice = [],
  rangeDays,
  onChangeRange,
  loading = false,
}: BusinessStatsChartProps) {
  const [hoveredIndex, setHoveredIndex] = useState<number | null>(null)
  const [filterSource, setFilterSource] = useState<'all' | 'nfc' | 'qr'>('all')

  // Totales del periodo
  const totalScans = daily.reduce((acc, d) => acc + d.total, 0)
  const totalNfc = daily.reduce((acc, d) => acc + d.nfc, 0)
  const totalQr = daily.reduce((acc, d) => acc + d.qr, 0)
  const nfcRatio = totalScans > 0 ? Math.round((totalNfc / totalScans) * 100) : 0
  const qrRatio = totalScans > 0 ? Math.round((totalQr / totalScans) * 100) : 0
  const avgPerDay = daily.length > 0 ? (totalScans / daily.length).toFixed(1) : '0'

  // Valor máximo para la escala vertical
  const rawMax = Math.max(
    ...daily.map(d => {
      if (filterSource === 'nfc') return d.nfc
      if (filterSource === 'qr') return d.qr
      return d.total
    }),
    0
  )
  const maxVal = rawMax === 0 ? 5 : rawMax <= 4 ? 5 : Math.ceil(rawMax * 1.15)
  const midVal = Math.round(maxVal / 2)

  const hoveredDay = hoveredIndex !== null && daily[hoveredIndex] ? daily[hoveredIndex] : null

  const formatDateLabel = (dateStr: string, isLast: boolean) => {
    if (isLast) return 'Hoy'
    try {
      const parts = dateStr.split('-')
      if (parts.length === 3) {
        const d = new Date(parseInt(parts[0]), parseInt(parts[1]) - 1, parseInt(parts[2]))
        return d.toLocaleDateString('es-ES', { day: 'numeric', month: 'short' })
      }
      return dateStr
    } catch {
      return dateStr
    }
  }

  const formatFullDate = (dateStr: string) => {
    try {
      const parts = dateStr.split('-')
      if (parts.length === 3) {
        const d = new Date(parseInt(parts[0]), parseInt(parts[1]) - 1, parseInt(parts[2]))
        return d.toLocaleDateString('es-ES', {
          weekday: 'long',
          day: 'numeric',
          month: 'long',
          year: 'numeric',
        })
      }
      return dateStr
    } catch {
      return dateStr
    }
  }

  // Ancho dinámico de barra según número de días
  const barMaxWidthClass =
    rangeDays <= 7 ? 'max-w-[44px]' : rangeDays <= 14 ? 'max-w-[32px]' : 'max-w-[18px]'

  return (
    <div className="bg-white border border-[#E7E5E4] rounded-3xl p-5 sm:p-7 shadow-xs space-y-6">
      {/* Cabecera del gráfico */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
        <div>
          <div className="flex items-center gap-2">
            <span className="w-8 h-8 rounded-xl bg-[#F3EFE6] border border-[#E5DFD3] flex items-center justify-center text-[#B45309]">
              <BarChart3 size={17} />
            </span>
            <h2 className="text-lg font-extrabold text-[#111827] tracking-tight">
              Evolución diaria de escaneos
            </h2>
          </div>
          {/* Subtítulo con altura fija para que NUNCA cause saltos de layout */}
          <div className="h-5 flex items-center mt-1">
            {hoveredDay ? (
              <p className="text-xs font-semibold text-[#111827] flex items-center gap-2 truncate">
                <span className="capitalize">{formatFullDate(hoveredDay.date)}:</span>
                <span className="text-[#B45309] font-bold">
                  {hoveredDay.total} escaneos
                </span>
                <span className="text-[#78716C] font-normal hidden sm:inline">
                  ({hoveredDay.nfc} NFC · {hoveredDay.qr} QR)
                </span>
              </p>
            ) : (
              <p className="text-xs text-[#78716C]">
                Pasa el ratón sobre cualquier día para ver el desglose en tiempo real.
              </p>
            )}
          </div>
        </div>

        {/* Selector de rango de días */}
        <div className="flex items-center gap-1.5 bg-[#FBFBF9] border border-[#E7E5E4] p-1 rounded-2xl self-start sm:self-auto">
          {[
            { label: '7 días', val: 7 },
            { label: '14 días', val: 14 },
            { label: '30 días', val: 30 },
          ].map(opt => (
            <button
              key={opt.val}
              onClick={() => onChangeRange(opt.val)}
              disabled={loading}
              className={`px-3 py-1.5 rounded-xl text-xs font-bold transition-all ${
                rangeDays === opt.val
                  ? 'bg-[#18181B] text-white shadow-xs'
                  : 'text-[#78716C] hover:text-[#111827] hover:bg-[#F3EFE6]'
              }`}
            >
              {opt.label}
            </button>
          ))}
        </div>
      </div>

      {/* Métricas destacadas del periodo y filtros interactivos */}
      <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
        <div
          onClick={() => setFilterSource('all')}
          className={`cursor-pointer border rounded-2xl p-3.5 transition-all select-none ${
            filterSource === 'all'
              ? 'bg-[#F3EFE6]/60 border-[#B45309]/50 shadow-2xs'
              : 'bg-[#FBFBF9] border-[#E7E5E4] hover:border-[#D6D3D1]'
          }`}
        >
          <div className="flex items-center justify-between text-[#78716C] mb-1">
            <span className="text-[11px] font-bold uppercase tracking-wider">Total periodo</span>
            <Layers size={13} />
          </div>
          <p className="text-2xl font-black text-[#111827]">{totalScans}</p>
          <span className="text-[10px] text-[#78716C] font-medium block mt-0.5">
            Media {avgPerDay} / día
          </span>
        </div>

        <div
          onClick={() => setFilterSource('nfc')}
          className={`cursor-pointer border rounded-2xl p-3.5 transition-all select-none ${
            filterSource === 'nfc'
              ? 'bg-amber-50 border-amber-400 shadow-2xs'
              : 'bg-[#FBFBF9] border-[#E7E5E4] hover:border-amber-200'
          }`}
        >
          <div className="flex items-center justify-between text-amber-700 mb-1">
            <span className="text-[11px] font-bold uppercase tracking-wider">Por NFC (Tap)</span>
            <Smartphone size={13} className="text-[#B45309]" />
          </div>
          <p className="text-2xl font-black text-[#B45309]">{totalNfc}</p>
          <span className="text-[10px] text-amber-800 font-semibold block mt-0.5">
            {nfcRatio}% del total
          </span>
        </div>

        <div
          onClick={() => setFilterSource('qr')}
          className={`cursor-pointer border rounded-2xl p-3.5 transition-all select-none ${
            filterSource === 'qr'
              ? 'bg-[#18181B] text-white border-[#18181B] shadow-2xs'
              : 'bg-[#FBFBF9] border-[#E7E5E4] hover:border-[#18181B]'
          }`}
        >
          <div className="flex items-center justify-between text-[#78716C] mb-1">
            <span
              className={`text-[11px] font-bold uppercase tracking-wider ${
                filterSource === 'qr' ? 'text-gray-300' : 'text-[#78716C]'
              }`}
            >
              Por QR (Cámara)
            </span>
            <QrCode size={13} className={filterSource === 'qr' ? 'text-white' : 'text-[#18181B]'} />
          </div>
          <p
            className={`text-2xl font-black ${
              filterSource === 'qr' ? 'text-white' : 'text-[#111827]'
            }`}
          >
            {totalQr}
          </p>
          <span
            className={`text-[10px] font-semibold block mt-0.5 ${
              filterSource === 'qr' ? 'text-gray-300' : 'text-[#78716C]'
            }`}
          >
            {qrRatio}% del total
          </span>
        </div>

        <div className="bg-[#FBFBF9] border border-[#E7E5E4] rounded-2xl p-3.5">
          <div className="flex items-center justify-between text-[#78716C] mb-1">
            <span className="text-[11px] font-bold uppercase tracking-wider">Días analizados</span>
            <Calendar size={13} />
          </div>
          <p className="text-2xl font-black text-[#111827]">{rangeDays}</p>
          <span className="text-[10px] text-[#78716C] font-medium block mt-0.5">
            Filtro: {filterSource === 'all' ? 'NFC + QR' : filterSource.toUpperCase()}
          </span>
        </div>
      </div>

      {/* Contenedor del Gráfico con ejes fijos y tooltips flotantes sin mover el layout */}
      <div className="relative pt-6 pb-2">
        <div className="flex">
          {/* Eje Y con valores numéricos */}
          <div className="w-7 shrink-0 flex flex-col justify-between text-[10px] text-[#A8A29E] font-mono font-medium pb-8 pr-2 text-right select-none">
            <span>{maxVal}</span>
            <span>{midVal}</span>
            <span>0</span>
          </div>

          {/* Área interactiva del gráfico */}
          <div className="relative flex-1">
            {/* Líneas guía horizontales de fondo */}
            <div className="absolute inset-0 bottom-8 flex flex-col justify-between pointer-events-none">
              <div className="border-b border-[#E7E5E4]/60 w-full" />
              <div className="border-b border-dashed border-[#E7E5E4]/60 w-full" />
              <div className="border-b border-[#E7E5E4] w-full" />
            </div>

            {/* Columnas del gráfico */}
            <div className="h-56 flex items-end gap-1 sm:gap-1.5 pb-8 relative">
              {daily.map((day, idx) => {
                const isHovered = hoveredIndex === idx
                let val = day.total
                if (filterSource === 'nfc') val = day.nfc
                if (filterSource === 'qr') val = day.qr

                const heightPercent = maxVal > 0 ? (val / maxVal) * 100 : 0

                // Proporciones de NFC y QR
                const nfcHeight = val > 0 ? (day.nfc / val) * 100 : 0
                const qrHeight = val > 0 ? (day.qr / val) * 100 : 0

                // Decidir si mostrar etiqueta en el eje X
                const isLast = idx === daily.length - 1
                const showLabel =
                  daily.length <= 7 ||
                  (daily.length <= 14 && idx % 2 === 0) ||
                  (daily.length > 14 && (idx % 5 === 0 || isLast))

                // Ajuste inteligente para evitar que el tooltip se corte en los bordes
                const tooltipPosClass =
                  idx <= 1
                    ? 'left-0 translate-x-0'
                    : idx >= daily.length - 2
                    ? 'right-0 translate-x-0'
                    : 'left-1/2 -translate-x-1/2'

                const arrowPosClass =
                  idx <= 1
                    ? 'left-4'
                    : idx >= daily.length - 2
                    ? 'right-4'
                    : 'left-1/2 -translate-x-1/2'

                return (
                  <div
                    key={day.date}
                    className="flex-1 h-full flex flex-col justify-end items-center relative group cursor-pointer"
                    onMouseEnter={() => setHoveredIndex(idx)}
                    onMouseLeave={() => setHoveredIndex(null)}
                  >
                    {/* Fondo resaltado de la columna al pasar el ratón (efecto columna activa) */}
                    <div
                      className={`absolute inset-x-0.5 top-0 bottom-8 rounded-xl transition-colors duration-150 pointer-events-none ${
                        isHovered ? 'bg-[#F3EFE6]/70' : 'group-hover:bg-[#F3EFE6]/25'
                      }`}
                    />

                    {/* Popover flotante absoluto: NO empuja ni mueve nada de la página */}
                    {isHovered && (
                      <div
                        className={`absolute bottom-[calc(100%-1.5rem)] z-30 pointer-events-none bg-[#18181B] text-white px-3.5 py-2 rounded-2xl shadow-2xl text-xs whitespace-nowrap animate-in fade-in zoom-in-95 duration-100 ${tooltipPosClass}`}
                      >
                        <p className="text-[10px] text-zinc-400 capitalize font-medium">
                          {formatFullDate(day.date)}
                        </p>
                        <p className="font-extrabold text-white text-sm my-0.5">
                          {val} {val === 1 ? 'escaneo' : 'escaneos'}
                        </p>
                        <div className="flex items-center gap-3 text-[11px] pt-1 mt-1 border-t border-zinc-700/80">
                          <span className="flex items-center gap-1 text-amber-400 font-semibold">
                            <span className="w-1.5 h-1.5 rounded-full bg-amber-400" />
                            {day.nfc} NFC
                          </span>
                          <span className="flex items-center gap-1 text-zinc-300 font-semibold">
                            <span className="w-1.5 h-1.5 rounded-full bg-zinc-300" />
                            {day.qr} QR
                          </span>
                        </div>
                        {/* Flechita decorativa inferior del popover */}
                        <div
                          className={`absolute top-full border-4 border-transparent border-t-[#18181B] ${arrowPosClass}`}
                        />
                      </div>
                    )}

                    {/* Barra de datos */}
                    <div
                      className="w-full flex justify-center z-10"
                      style={{ height: `${heightPercent}%` }}
                    >
                      {val > 0 && (
                        <div
                          className={`w-full ${barMaxWidthClass} h-full rounded-t-md overflow-hidden transition-all duration-200 flex flex-col justify-end shadow-2xs ${
                            isHovered ? 'brightness-110 shadow-sm ring-1 ring-amber-500/40' : ''
                          }`}
                        >
                          {filterSource === 'nfc' ? (
                            <div className="w-full h-full bg-[#D97706]" />
                          ) : filterSource === 'qr' ? (
                            <div className="w-full h-full bg-[#18181B]" />
                          ) : (
                            <div className="w-full h-full flex flex-col-reverse">
                              {day.nfc > 0 && (
                                <div
                                  style={{ height: `${nfcHeight}%` }}
                                  className="w-full bg-[#D97706]"
                                />
                              )}
                              {day.qr > 0 && (
                                <div
                                  style={{ height: `${qrHeight}%` }}
                                  className="w-full bg-[#18181B]"
                                />
                              )}
                            </div>
                          )}
                        </div>
                      )}
                    </div>

                    {/* Etiqueta de fecha fija en el eje X */}
                    <div className="absolute -bottom-6 inset-x-0 flex justify-center pointer-events-none">
                      {showLabel && (
                        <span
                          className={`text-[10px] font-medium truncate ${
                            isHovered ? 'text-[#111827] font-bold' : 'text-[#A8A29E]'
                          }`}
                        >
                          {formatDateLabel(day.date, isLast)}
                        </span>
                      )}
                    </div>
                  </div>
                )
              })}
            </div>
          </div>
        </div>
      </div>

      {/* Leyenda y aclaraciones */}
      <div className="flex flex-wrap items-center justify-between gap-3 text-xs text-[#78716C] pt-2 border-t border-[#E7E5E4]">
        <div className="flex items-center gap-4">
          <div className="flex items-center gap-1.5">
            <span className="w-3 h-3 rounded-md bg-[#D97706]" />
            <span className="font-medium text-[#111827]">Toque NFC (Dispositivos móviles)</span>
          </div>
          <div className="flex items-center gap-1.5">
            <span className="w-3 h-3 rounded-md bg-[#18181B]" />
            <span className="font-medium text-[#111827]">Escaneo QR (Cámara)</span>
          </div>
        </div>

        <div className="flex items-center gap-1 text-[11px] text-[#A8A29E]">
          <Info size={13} />
          <span>Datos agregados en tiempo real según la zona horaria UTC</span>
        </div>
      </div>

      {/* Desglose de dispositivos físicos con este enlace */}
      {byDevice.length > 0 && (
        <div className="mt-6 pt-5 border-t border-[#E7E5E4] space-y-3">
          <div className="flex items-center justify-between">
            <div>
              <h3 className="text-sm font-bold text-[#111827] flex items-center gap-1.5">
                <Smartphone size={15} className="text-[#B45309]" />
                <span>Dispositivos físicos programados con tu enlace</span>
              </h3>
              <p className="text-xs text-[#78716C]">
                Tienes {byDevice.length} stand{byDevice.length > 1 ? 's' : ''} físico{byDevice.length > 1 ? 's' : ''} activo{byDevice.length > 1 ? 's' : ''} asociado{byDevice.length > 1 ? 's' : ''} a tu cuenta.
              </p>
            </div>
            <span className="text-xs font-mono font-bold bg-[#F3EFE6] border border-[#E5DFD3] text-[#78716C] px-2.5 py-1 rounded-xl">
              {byDevice.length} soporte{byDevice.length > 1 ? 's' : ''}
            </span>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-3">
            {byDevice.map(dev => (
              <div
                key={dev.deviceId}
                className="bg-[#FBFBF9] border border-[#E7E5E4] rounded-2xl p-3.5 text-xs space-y-2 hover:border-[#D6D3D1] transition-colors"
              >
                <div className="flex items-center justify-between">
                  <span className="font-bold text-[#111827] truncate max-w-[150px]">
                    {dev.label}
                  </span>
                  <span className="text-[10px] font-mono uppercase bg-white border border-[#E7E5E4] px-1.5 py-0.5 rounded text-[#78716C]">
                    {dev.token}
                  </span>
                </div>

                <div className="flex items-center justify-between text-[#78716C]">
                  <span>Escaneos ({rangeDays}d):</span>
                  <span className="font-extrabold text-[#111827]">{dev.totalScans}</span>
                </div>

                <div className="flex items-center justify-between text-[11px] pt-1 border-t border-[#E7E5E4]">
                  <span className="text-[#B45309] font-medium">NFC: {dev.nfcScans}</span>
                  <span className="text-[#18181B] font-medium">QR: {dev.qrScans}</span>
                </div>
              </div>
            ))}
          </div>

          <div className="bg-[#F3EFE6]/60 border border-[#E5DFD3] rounded-2xl p-3 flex items-start gap-2.5 text-xs text-[#78716C]">
            <Sparkles size={16} className="text-[#B45309] shrink-0 mt-0.5" />
            <p>
              <strong className="text-[#111827] font-semibold">¿Cómo funciona la grabación NFC?</strong> Cada chip NFC viene grabado de fábrica con el enlace permanente de redirección único de ese soporte. No hace falta volver a regrabar el chip físico para cambiar el destino: cualquier cambio que guardes arriba se aplica instantáneamente en la nube.
            </p>
          </div>
        </div>
      )}
    </div>
  )
}
