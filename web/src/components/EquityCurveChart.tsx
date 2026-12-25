import { useMemo, useState, type MouseEvent } from 'react';
import { formatCurrency, formatDateTime, formatPercent } from '../lib/format';
import type { EquityCurvePointDto } from '../types/api';

interface CompareSeries {
  label: string;
  points: EquityCurvePointDto[];
  color?: string;
}

interface EquityCurveChartProps {
  primaryLabel: string;
  points: EquityCurvePointDto[];
  initialBalance: number;
  compareSeries?: CompareSeries | null;
  height?: number;
}

const CHART_W = 860;
const PAD_LEFT = 64;
const PAD_RIGHT = 20;
const PAD_TOP = 18;
const PAD_BOTTOM = 30;

export function EquityCurveChart({
  primaryLabel,
  points,
  initialBalance,
  compareSeries = null,
  height = 280,
}: EquityCurveChartProps) {
  const [userMode, setUserMode] = useState<'roi' | 'equity'>('equity');
  const [hoverIdx, setHoverIdx] = useState<number | null>(null);

  // Automatically compare on a shared % ROI scale when overlaying a friend's curve.
  const mode: 'roi' | 'equity' = compareSeries ? 'roi' : userMode;

  const {
    primaryCoords,
    compareCoords,
    minY,
    maxY,
    yTicks,
    baselineY,
    areaPath,
    linePath,
    comparePath,
    isPositive,
    minT,
    maxT,
  } = useMemo(() => {
    const safePrimary = points.length > 0 ? points : [];
    const safeCompare = compareSeries?.points ?? [];
    const allPts = compareSeries ? [...safePrimary, ...safeCompare] : safePrimary;

    const getValue = (p: EquityCurvePointDto) => (mode === 'roi' ? p.returnPercent : p.equity);
    const baseline = mode === 'roi' ? 0 : initialBalance;

    let localMinY = baseline;
    let localMaxY = baseline;
    let localMinT = Number.POSITIVE_INFINITY;
    let localMaxT = Number.NEGATIVE_INFINITY;

    for (const p of allPts) {
      const v = getValue(p);
      const t = new Date(p.timestamp).getTime();
      if (v < localMinY) localMinY = v;
      if (v > localMaxY) localMaxY = v;
      if (t < localMinT) localMinT = t;
      if (t > localMaxT) localMaxT = t;
    }

    if (!Number.isFinite(localMinT) || !Number.isFinite(localMaxT)) {
      localMinT = Date.now() - 3600_000;
      localMaxT = Date.now();
    }

    const spanY = localMaxY - localMinY;
    const padY = spanY > 0 ? spanY * 0.14 : mode === 'roi' ? 1 : Math.max(initialBalance * 0.005, 100);
    const adjMinY = localMinY - padY;
    const adjMaxY = localMaxY + padY;
    const innerW = CHART_W - PAD_LEFT - PAD_RIGHT;
    const innerH = height - PAD_TOP - PAD_BOTTOM;

    const xOf = (ts: number, idx: number, total: number) => {
      if (localMaxT > localMinT) {
        return PAD_LEFT + ((ts - localMinT) / (localMaxT - localMinT)) * innerW;
      }
      return total > 1 ? PAD_LEFT + (idx / (total - 1)) * innerW : PAD_LEFT + innerW / 2;
    };

    const yOf = (val: number) => {
      if (adjMaxY <= adjMinY) return PAD_TOP + innerH / 2;
      return PAD_TOP + (1 - (val - adjMinY) / (adjMaxY - adjMinY)) * innerH;
    };

    const pCoords = safePrimary.map((p, i) => ({
      x: xOf(new Date(p.timestamp).getTime(), i, safePrimary.length),
      y: yOf(getValue(p)),
      point: p,
    }));

    const cCoords = safeCompare.map((p, i) => ({
      x: xOf(new Date(p.timestamp).getTime(), i, safeCompare.length),
      y: yOf(getValue(p)),
      point: p,
    }));

    const bY = yOf(baseline);

    const buildLine = (coords: { x: number; y: number }[]) => {
      if (coords.length === 0) return '';
      if (coords.length === 1) {
        return `M ${PAD_LEFT} ${coords[0].y.toFixed(2)} L ${CHART_W - PAD_RIGHT} ${coords[0].y.toFixed(2)}`;
      }
      return coords
        .map((c, i) => `${i === 0 ? 'M' : 'L'} ${c.x.toFixed(2)} ${c.y.toFixed(2)}`)
        .join(' ');
    };

    const lPath = buildLine(pCoords);
    const aPath =
      pCoords.length > 1
        ? `${lPath} L ${pCoords[pCoords.length - 1].x.toFixed(2)} ${(PAD_TOP + innerH).toFixed(2)} L ${pCoords[0].x.toFixed(2)} ${(PAD_TOP + innerH).toFixed(2)} Z`
        : '';

    const cPath = buildLine(cCoords);

    const tickCount = 4;
    const ticks = Array.from({ length: tickCount + 1 }, (_, i) => {
      const ratio = i / tickCount;
      const val = adjMinY + (adjMaxY - adjMinY) * ratio;
      return { val, y: yOf(val) };
    });

    const lastVal = safePrimary.length > 0 ? getValue(safePrimary[safePrimary.length - 1]) : baseline;

    return {
      primaryCoords: pCoords,
      compareCoords: cCoords,
      minY: adjMinY,
      maxY: adjMaxY,
      yTicks: ticks,
      baselineY: bY,
      areaPath: aPath,
      linePath: lPath,
      comparePath: cPath,
      isPositive: lastVal >= baseline,
      minT: localMinT,
      maxT: localMaxT,
    };
  }, [points, compareSeries, mode, initialBalance, height]);

  const strokeColor = isPositive ? '#089981' : '#f23645';
  const compareColor = compareSeries?.color ?? '#f59e0b';
  const innerH = height - PAD_TOP - PAD_BOTTOM;

  const handleMouseMove = (e: MouseEvent<SVGSVGElement>) => {
    if (primaryCoords.length === 0) return;
    const rect = e.currentTarget.getBoundingClientRect();
    const relX = ((e.clientX - rect.left) / rect.width) * CHART_W;
    let best = 0;
    let bestDist = Number.POSITIVE_INFINITY;
    for (let i = 0; i < primaryCoords.length; i++) {
      const d = Math.abs(primaryCoords[i].x - relX);
      if (d < bestDist) {
        bestDist = d;
        best = i;
      }
    }
    setHoverIdx(best);
  };

  const activePrimary = hoverIdx !== null ? primaryCoords[hoverIdx] : null;
  const activeCompare = useMemo(() => {
    if (!activePrimary || compareCoords.length === 0) return null;
    const targetT = new Date(activePrimary.point.timestamp).getTime();
    let best = compareCoords[0];
    let bestDist = Number.POSITIVE_INFINITY;
    for (const c of compareCoords) {
      const d = Math.abs(new Date(c.point.timestamp).getTime() - targetT);
      if (d < bestDist) {
        bestDist = d;
        best = c;
      }
    }
    return best;
  }, [activePrimary, compareCoords]);

  const hasFlatOnly = maxY === minY || points.length <= 1;

  return (
    <div className="rounded-xl border border-[#242936] bg-[#131722] p-4">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-3 text-xs">
          <div className="flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-full" style={{ backgroundColor: strokeColor }} />
            <span className="font-semibold text-white">{primaryLabel}</span>
          </div>
          {compareSeries && (
            <div className="flex items-center gap-1.5">
              <span
                className="h-2 w-2 rounded-full"
                style={{ backgroundColor: compareColor }}
              />
              <span className="font-medium text-amber-200">{compareSeries.label}</span>
            </div>
          )}
        </div>

        <div className="flex items-center gap-1 rounded-md bg-[#0b0e14] p-0.5 text-[11px]">
          <button
            type="button"
            disabled={Boolean(compareSeries)}
            onClick={() => setUserMode('equity')}
            className={`cursor-pointer rounded px-2.5 py-1 font-medium transition disabled:cursor-not-allowed disabled:opacity-40 ${
              mode === 'equity' ? 'bg-[#1e222d] text-white' : 'text-[#868993] hover:text-white'
            }`}
          >
            $ Equity
          </button>
          <button
            type="button"
            onClick={() => setUserMode('roi')}
            className={`cursor-pointer rounded px-2.5 py-1 font-medium transition ${
              mode === 'roi' ? 'bg-[#1e222d] text-white' : 'text-[#868993] hover:text-white'
            }`}
          >
            % ROI
          </button>
        </div>
      </div>

      <div className="relative w-full">
        {points.length === 0 ? (
          <div
            className="flex items-center justify-center rounded-lg border border-dashed border-[#242936] text-xs text-[#686d78]"
            style={{ height }}
          >
            No equity history yet. Place your first trade to build your curve.
          </div>
        ) : (
          <svg
            viewBox={`0 0 ${CHART_W} ${height}`}
            className="h-auto w-full select-none"
            onMouseMove={handleMouseMove}
            onMouseLeave={() => setHoverIdx(null)}
          >
            <defs>
              <linearGradient id="paEquityGrad" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor={strokeColor} stopOpacity="0.28" />
                <stop offset="100%" stopColor={strokeColor} stopOpacity="0.01" />
              </linearGradient>
            </defs>

            {/* Horizontal grid & Y axis labels */}
            {yTicks.map((t, i) => (
              <g key={i}>
                <line
                  x1={PAD_LEFT}
                  y1={t.y}
                  x2={CHART_W - PAD_RIGHT}
                  y2={t.y}
                  stroke="#1f2533"
                  strokeWidth="1"
                />
                <text
                  x={PAD_LEFT - 8}
                  y={t.y + 3.5}
                  textAnchor="end"
                  className="fill-[#686d78] font-mono text-[10px]"
                >
                  {mode === 'roi'
                    ? `${t.val >= 0 ? '+' : ''}${t.val.toFixed(1)}%`
                    : `$${(t.val / 1000).toFixed(t.val >= 100000 ? 1 : 2)}k`}
                </text>
              </g>
            ))}

            {/* Baseline reference line */}
            <line
              x1={PAD_LEFT}
              y1={baselineY}
              x2={CHART_W - PAD_RIGHT}
              y2={baselineY}
              stroke="#3b4356"
              strokeDasharray="4 4"
              strokeWidth="1"
            />

            {/* Primary gradient area & line */}
            {areaPath && <path d={areaPath} fill="url(#paEquityGrad)" />}
            {linePath && (
              <path
                d={linePath}
                fill="none"
                stroke={strokeColor}
                strokeWidth="2.2"
                strokeLinejoin="round"
                strokeLinecap="round"
              />
            )}

            {/* Comparison friend curve */}
            {comparePath && (
              <path
                d={comparePath}
                fill="none"
                stroke={compareColor}
                strokeWidth="2"
                strokeDasharray="5 3"
                strokeLinejoin="round"
                strokeLinecap="round"
              />
            )}

            {/* Dots when curve is short */}
            {primaryCoords.length <= 20 &&
              primaryCoords.map((c, i) => (
                <circle key={i} cx={c.x} cy={c.y} r="2.6" fill={strokeColor} />
              ))}

            {/* Hover crosshair */}
            {activePrimary && (
              <g>
                <line
                  x1={activePrimary.x}
                  y1={PAD_TOP}
                  x2={activePrimary.x}
                  y2={PAD_TOP + innerH}
                  stroke="#4c556a"
                  strokeDasharray="3 3"
                  strokeWidth="1"
                />
                <circle
                  cx={activePrimary.x}
                  cy={activePrimary.y}
                  r="4.5"
                  fill={strokeColor}
                  stroke="#0b0e14"
                  strokeWidth="2"
                />
                {activeCompare && (
                  <circle
                    cx={activeCompare.x}
                    cy={activeCompare.y}
                    r="4"
                    fill={compareColor}
                    stroke="#0b0e14"
                    strokeWidth="2"
                  />
                )}
              </g>
            )}

            {/* X axis start / end timestamps */}
            <text
              x={PAD_LEFT}
              y={height - 8}
              textAnchor="start"
              className="fill-[#686d78] font-mono text-[10px]"
            >
              {new Date(minT).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}
            </text>
            <text
              x={CHART_W - PAD_RIGHT}
              y={height - 8}
              textAnchor="end"
              className="fill-[#686d78] font-mono text-[10px]"
            >
              {hasFlatOnly
                ? 'Live'
                : new Date(maxT).toLocaleDateString(undefined, {
                    month: 'short',
                    day: 'numeric',
                    hour: '2-digit',
                    minute: '2-digit',
                  })}
            </text>
          </svg>
        )}

        {/* Tooltip */}
        {activePrimary && (
          <div className="pointer-events-none absolute top-2 right-4 rounded-lg border border-[#2e3446] bg-[#0b0e14]/95 px-3 py-2 text-[11px] shadow-xl backdrop-blur-xs">
            <div className="mb-1 font-mono text-[10px] text-[#868993]">
              {formatDateTime(activePrimary.point.timestamp)}
            </div>
            <div className="flex items-center justify-between gap-4 font-mono tabular-nums">
              <span className="font-sans text-[#d1d4dc]">{primaryLabel}</span>
              <span className={activePrimary.point.returnPercent >= 0 ? 'text-[#089981]' : 'text-[#f23645]'}>
                {mode === 'roi'
                  ? formatPercent(activePrimary.point.returnPercent)
                  : formatCurrency(activePrimary.point.equity)}
              </span>
            </div>
            <div className="flex items-center justify-between gap-4 font-mono text-[10px] text-[#868993] tabular-nums">
              <span className="font-sans">Drawdown</span>
              <span>-{activePrimary.point.drawdownPercent.toFixed(2)}%</span>
            </div>
            {compareSeries && activeCompare && (
              <div className="mt-1.5 border-t border-[#1e222d] pt-1.5">
                <div className="flex items-center justify-between gap-4 font-mono tabular-nums">
                  <span className="font-sans text-amber-200">{compareSeries.label}</span>
                  <span className={activeCompare.point.returnPercent >= 0 ? 'text-[#089981]' : 'text-[#f23645]'}>
                    {formatPercent(activeCompare.point.returnPercent)}
                  </span>
                </div>
                <div className="flex items-center justify-between gap-4 font-mono text-[10px] text-[#868993] tabular-nums">
                  <span className="font-sans">Drawdown</span>
                  <span>-{activeCompare.point.drawdownPercent.toFixed(2)}%</span>
                </div>
              </div>
            )}
          </div>
        )}
      </div>
    </div>
  );
}

export function EquitySparkline({ points }: { points: EquityCurvePointDto[] }) {
  const width = 76;
  const height = 24;

  const { d, color } = useMemo(() => {
    if (points.length === 0) {
      return { d: `M 0 ${height / 2} L ${width} ${height / 2}`, color: '#686d78' };
    }
    const vals = points.map((p) => p.returnPercent);
    const minV = Math.min(0, ...vals);
    const maxV = Math.max(0, ...vals);
    const span = maxV - minV || 1;
    const coords = points.map((p, i) => {
      const x = points.length > 1 ? (i / (points.length - 1)) * width : width / 2;
      const y = height - 2 - ((p.returnPercent - minV) / span) * (height - 4);
      return `${i === 0 ? 'M' : 'L'} ${x.toFixed(1)} ${y.toFixed(1)}`;
    });
    const last = points[points.length - 1].returnPercent;
    return {
      d: points.length === 1 ? `M 0 ${height / 2} L ${width} ${height / 2}` : coords.join(' '),
      color: last > 0 ? '#089981' : last < 0 ? '#f23645' : '#686d78',
    };
  }, [points]);

  return (
    <svg width={width} height={height} viewBox={`0 0 ${width} ${height}`} className="overflow-visible">
      <path d={d} fill="none" stroke={color} strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  );
}
