import {
  CandlestickSeries,
  ColorType,
  CrosshairMode,
  HistogramSeries,
  LineSeries,
  LineStyle,
  createChart,
  type IChartApi,
  type IPriceLine,
  type ISeriesApi,
  type Logical,
  type SeriesType,
  type Time,
  type UTCTimestamp,
} from 'lightweight-charts';
import {
  BarChart3,
  Clock,
  Eye,
  EyeOff,
  Layers,
  Radio,
  Settings2,
  Trash2,
  X,
} from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useAuth } from '../context/AuthContext';
import { useTrading } from '../context/TradingContext';
import { api } from '../lib/apiClient';
import {
  TIMEZONE_PRESETS,
  drawingLabel,
  formatChartTime,
  formatTickMark,
  loadDrawings,
  loadIndicators,
  loadSavedTimeZone,
  resolveIanaTimeZone,
  saveDrawings,
  saveIndicators,
  saveTimeZone,
  type ChartDrawing,
  type DrawingPoint,
  type DrawingTool,
} from '../lib/drawings';
import {
  decimalsFromStep,
  formatPrice,
  formatQuantity,
  intervalToSeconds,
  quoteMidPrice,
} from '../lib/format';
import {
  MAX_TOTAL_INDICATORS,
  canAddIndicator,
  computeBollingerBands,
  computeEma,
  computeMacd,
  computeRsi,
  computeSma,
  computeVwap,
  createIndicatorInstance,
  formatIndicatorTitle,
  type IndicatorInstance,
  type IndicatorType,
} from '../lib/indicators';
import type { CandleInterval, MarketCandleDto } from '../types/api';
import { DrawingToolbar } from './DrawingToolbar';
import { IndicatorManagerModal, IndicatorSettingsModal } from './IndicatorManagerModal';

const INTERVALS: CandleInterval[] = ['1m', '5m', '15m', '1h', '4h', '1d'];
const FIB_LEVELS = [0, 0.236, 0.382, 0.5, 0.618, 0.786, 1];

function createDrawingId(): string {
  return `d-${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

function unixFromChartTime(time: Time): number | null {
  if (typeof time === 'number') return time;
  if (typeof time === 'string') {
    const parsed = Date.parse(time);
    return Number.isFinite(parsed) ? Math.floor(parsed / 1000) : null;
  }
  return null;
}

export function CandleChart() {
  const { user } = useAuth();
  const {
    selectedInstrument,
    selectedInterval,
    setSelectedInterval,
    quotesBySymbol,
    portfolio,
    activeOrders,
  } = useTrading();

  const userId = user?.userId ?? null;
  const symbol = selectedInstrument?.symbol ?? '';
  const tickSize = selectedInstrument?.tickSize ?? 0.01;
  const quoteMeta = symbol ? quotesBySymbol[symbol] : undefined;
  const quote = quoteMeta?.quote;

  const wrapperRef = useRef<HTMLDivElement | null>(null);
  const containerRef = useRef<HTMLDivElement | null>(null);
  const overlayCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const chartRef = useRef<IChartApi | null>(null);
  const candleSeriesRef = useRef<ISeriesApi<'Candlestick'> | null>(null);
  const indicatorSeriesRef = useRef<ISeriesApi<SeriesType>[]>([]);
  const priceLinesRef = useRef<IPriceLine[]>([]);
  const candlesRef = useRef<MarketCandleDto[]>([]);
  const loadedSymbolRef = useRef<string>('');
  const loadedIntervalRef = useRef<CandleInterval>('1m');

  const [source, setSource] = useState<string>('');
  const [loading, setLoading] = useState<boolean>(false);
  const [error, setError] = useState<string | null>(null);
  const [candleVersion, setCandleVersion] = useState<number>(0);

  // Timezone state (default New York ET)
  const [timeZoneId, setTimeZoneId] = useState<string>(() => loadSavedTimeZone());
  const ianaTimeZone = useMemo(() => resolveIanaTimeZone(timeZoneId), [timeZoneId]);

  // Configurable multi-instance indicators
  const [indicators, setIndicators] = useState<IndicatorInstance[]>(() => loadIndicators(userId));
  const [indicatorModalOpen, setIndicatorModalOpen] = useState(false);
  const [editingIndicatorId, setEditingIndicatorId] = useState<string | null>(null);

  const editingIndicator = useMemo(
    () => indicators.find((i) => i.instanceId === editingIndicatorId) ?? null,
    [indicators, editingIndicatorId],
  );

  // Drawing state (persisted per user + per symbol)
  const [activeTool, setActiveTool] = useState<DrawingTool>('cursor');
  const [drawings, setDrawings] = useState<ChartDrawing[]>([]);
  const [draftStart, setDraftStart] = useState<DrawingPoint | null>(null);
  const [draftCurrent, setDraftCurrent] = useState<DrawingPoint | null>(null);
  const [hoverPoint, setHoverPoint] = useState<{ x: number; y: number; price: number } | null>(null);
  const [drawingsPopoverOpen, setDrawingsPopoverOpen] = useState(false);

  const drawingsRef = useRef<ChartDrawing[]>(drawings);
  drawingsRef.current = drawings;
  const activeToolRef = useRef<DrawingTool>(activeTool);
  activeToolRef.current = activeTool;
  const draftStartRef = useRef<DrawingPoint | null>(draftStart);
  draftStartRef.current = draftStart;
  const draftCurrentRef = useRef<DrawingPoint | null>(draftCurrent);
  draftCurrentRef.current = draftCurrent;
  const hoverPointRef = useRef<{ x: number; y: number; price: number } | null>(hoverPoint);
  hoverPointRef.current = hoverPoint;
  const selectedIntervalRef = useRef<CandleInterval>(selectedInterval);
  selectedIntervalRef.current = selectedInterval;
  const tickSizeRef = useRef<number>(tickSize);
  tickSizeRef.current = tickSize;

  useEffect(() => {
    setIndicators(loadIndicators(userId));
  }, [userId]);

  useEffect(() => {
    saveIndicators(userId, indicators);
  }, [userId, indicators]);

  useEffect(() => {
    if (!symbol) {
      setDrawings([]);
      return;
    }
    setDrawings(loadDrawings(userId, symbol));
    setDraftStart(null);
    setDraftCurrent(null);
  }, [userId, symbol]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setActiveTool('cursor');
        setDraftStart(null);
        setDraftCurrent(null);
        setHoverPoint(null);
        setIndicatorModalOpen(false);
        setEditingIndicatorId(null);
        setDrawingsPopoverOpen(false);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  const persistDrawings = useCallback(
    (updater: (prev: ChartDrawing[]) => ChartDrawing[]) => {
      setDrawings((prev) => {
        const next = updater(prev);
        if (symbol) saveDrawings(userId, symbol, next);
        return next;
      });
    },
    [userId, symbol],
  );

  const projectTimeToX = useCallback((timeSec: number): number | null => {
    const chart = chartRef.current;
    if (!chart) return null;
    const ts = chart.timeScale();
    const direct = ts.timeToCoordinate(timeSec as UTCTimestamp);
    if (direct !== null) return direct;

    const bars = candlesRef.current;
    if (bars.length === 0) return null;
    const intSec = intervalToSeconds(selectedIntervalRef.current);

    if (timeSec < bars[0].timeUnixSeconds) {
      return ts.logicalToCoordinate(((timeSec - bars[0].timeUnixSeconds) / intSec) as Logical);
    }
    if (timeSec > bars[bars.length - 1].timeUnixSeconds) {
      return ts.logicalToCoordinate(
        (bars.length - 1 + (timeSec - bars[bars.length - 1].timeUnixSeconds) / intSec) as Logical,
      );
    }

    let lo = 0;
    let hi = bars.length - 1;
    while (lo <= hi) {
      const mid = (lo + hi) >> 1;
      if (bars[mid].timeUnixSeconds === timeSec) return ts.logicalToCoordinate(mid as Logical);
      if (bars[mid].timeUnixSeconds < timeSec) lo = mid + 1;
      else hi = mid - 1;
    }
    const leftIdx = Math.max(0, hi);
    const rightIdx = Math.min(bars.length - 1, lo);
    if (leftIdx === rightIdx) return ts.logicalToCoordinate(leftIdx as Logical);
    const t0 = bars[leftIdx].timeUnixSeconds;
    const t1 = bars[rightIdx].timeUnixSeconds;
    const frac = t1 > t0 ? (timeSec - t0) / (t1 - t0) : 0;
    return ts.logicalToCoordinate((leftIdx + frac) as Logical);
  }, []);

  const unprojectXToTime = useCallback((x: number): number | null => {
    const chart = chartRef.current;
    if (!chart) return null;
    const ts = chart.timeScale();
    const direct = ts.coordinateToTime(x);
    if (direct !== null) {
      const unix = unixFromChartTime(direct);
      if (unix !== null) return unix;
    }
    const logical = ts.coordinateToLogical(x);
    const bars = candlesRef.current;
    if (logical === null || bars.length === 0) return null;

    const intSec = intervalToSeconds(selectedIntervalRef.current);
    const idx = Math.round(logical);
    if (idx >= 0 && idx < bars.length) return bars[idx].timeUnixSeconds;
    if (idx < 0) return bars[0].timeUnixSeconds + idx * intSec;
    return bars[bars.length - 1].timeUnixSeconds + (idx - (bars.length - 1)) * intSec;
  }, []);

  const renderOverlay = useCallback(() => {
    const canvas = overlayCanvasRef.current;
    const chart = chartRef.current;
    const series = candleSeriesRef.current;
    const container = containerRef.current;
    if (!canvas || !chart || !series || !container) return;

    const width = container.clientWidth;
    const height = container.clientHeight;
    if (width <= 0 || height <= 0) return;

    const dpr = window.devicePixelRatio || 1;
    if (canvas.width !== Math.round(width * dpr) || canvas.height !== Math.round(height * dpr)) {
      canvas.width = Math.round(width * dpr);
      canvas.height = Math.round(height * dpr);
    }

    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, width, height);

    const panes = chart.panes();
    const rawPaneH = panes.length > 0 && typeof panes[0].getHeight === 'function' ? panes[0].getHeight() : 0;
    const mainPaneHeight = rawPaneH > 0 ? rawPaneH : Math.max(0, height - 28);
    const priceScaleWidth = chart.priceScale('right').width() || 65;
    const drawWidth = Math.max(0, width - priceScaleWidth);

    ctx.save();
    ctx.beginPath();
    ctx.rect(0, 0, drawWidth, mainPaneHeight);
    ctx.clip();

    ctx.font = '10px "JetBrains Mono", ui-monospace, monospace';
    ctx.textBaseline = 'middle';
    const tSize = tickSizeRef.current;

    const list: ChartDrawing[] = [...drawingsRef.current];
    const start = draftStartRef.current;
    const current = draftCurrentRef.current;
    const tool = activeToolRef.current;

    if (start && current && tool !== 'cursor' && tool !== 'hline') {
      list.push({
        id: '__draft__',
        type: tool,
        p1: start,
        p2: current,
        color:
          tool === 'longBox'
            ? '#089981'
            : tool === 'shortBox'
              ? '#f23645'
              : tool === 'fib'
                ? '#f59e0b'
                : '#60a5fa',
      });
    }

    for (const d of list) {
      if (d.type === 'hline') {
        const y = series.priceToCoordinate(d.price);
        if (y === null) continue;
        ctx.strokeStyle = d.color;
        ctx.lineWidth = 1.5;
        ctx.setLineDash([6, 4]);
        ctx.beginPath();
        ctx.moveTo(0, y);
        ctx.lineTo(drawWidth, y);
        ctx.stroke();
        ctx.setLineDash([]);

        const label = formatPrice(d.price, tSize);
        const tw = ctx.measureText(label).width + 10;
        ctx.fillStyle = d.color;
        ctx.fillRect(drawWidth - tw - 4, y - 8, tw, 16);
        ctx.fillStyle = '#0b0e14';
        ctx.fillText(label, drawWidth - tw + 1, y);
        continue;
      }

      const x1 = projectTimeToX(d.p1.time);
      const y1 = series.priceToCoordinate(d.p1.price);
      const x2 = projectTimeToX(d.p2.time);
      const y2 = series.priceToCoordinate(d.p2.price);
      if (x1 === null || y1 === null || x2 === null || y2 === null) continue;

      if (d.type === 'trendline') {
        ctx.strokeStyle = d.color;
        ctx.lineWidth = 2;
        ctx.setLineDash(d.id === '__draft__' ? [5, 4] : []);
        ctx.beginPath();
        ctx.moveTo(x1, y1);
        ctx.lineTo(x2, y2);
        ctx.stroke();
        ctx.setLineDash([]);

        ctx.fillStyle = d.color;
        ctx.beginPath();
        ctx.arc(x1, y1, 3.5, 0, Math.PI * 2);
        ctx.arc(x2, y2, 3.5, 0, Math.PI * 2);
        ctx.fill();
      } else if (d.type === 'range') {
        const rx = Math.min(x1, x2);
        const ry = Math.min(y1, y2);
        const rw = Math.abs(x2 - x1);
        const rh = Math.abs(y2 - y1);
        const isUp = d.p2.price >= d.p1.price;
        const color = isUp ? '#089981' : '#f23645';

        ctx.fillStyle = isUp ? 'rgba(8, 153, 129, 0.16)' : 'rgba(242, 54, 69, 0.16)';
        ctx.fillRect(rx, ry, rw, rh);
        ctx.strokeStyle = color;
        ctx.lineWidth = 1.25;
        ctx.setLineDash([4, 3]);
        ctx.strokeRect(rx, ry, rw, rh);
        ctx.setLineDash([]);

        const diff = d.p2.price - d.p1.price;
        const pct = d.p1.price > 0 ? (diff / d.p1.price) * 100 : 0;
        const bars = Math.round(
          Math.abs(d.p2.time - d.p1.time) / intervalToSeconds(selectedIntervalRef.current),
        );
        const text = `${diff >= 0 ? '+' : ''}${formatPrice(diff, tSize)} (${pct >= 0 ? '+' : ''}${pct.toFixed(2)}%) · ${bars} bars`;
        const tw = ctx.measureText(text).width + 12;
        const bx = Math.max(4, Math.min(drawWidth - tw - 4, rx + rw / 2 - tw / 2));
        const by = Math.max(12, Math.min(mainPaneHeight - 12, ry - 12));

        ctx.fillStyle = color;
        ctx.fillRect(bx, by - 9, tw, 18);
        ctx.fillStyle = '#ffffff';
        ctx.fillText(text, bx + 6, by);
      } else if (d.type === 'fib') {
        const leftX = Math.min(x1, x2);
        const rightX = Math.max(x1, x2, leftX + 70);
        const diff = d.p2.price - d.p1.price;

        for (const lvl of FIB_LEVELS) {
          const price = d.p2.price - diff * lvl;
          const ly = series.priceToCoordinate(price);
          if (ly === null) continue;
          const lineColor = lvl === 0.618 || lvl === 0.5 ? '#f59e0b' : 'rgba(148, 163, 184, 0.8)';
          ctx.strokeStyle = lineColor;
          ctx.lineWidth = lvl === 0.618 ? 1.5 : 1;
          ctx.setLineDash(lvl === 0 || lvl === 1 ? [] : [4, 3]);
          ctx.beginPath();
          ctx.moveTo(leftX, ly);
          ctx.lineTo(rightX, ly);
          ctx.stroke();
          ctx.setLineDash([]);

          ctx.fillStyle = lineColor;
          ctx.fillText(`${lvl.toFixed(3)} (${formatPrice(price, tSize)})`, leftX + 4, ly - 7);
        }
      } else if (d.type === 'longBox' || d.type === 'shortBox') {
        const isLong = d.type === 'longBox';
        const entry = d.p1.price;
        const stop = d.p2.price;
        const risk = Math.abs(entry - stop);
        if (risk <= 0) continue;
        const target = isLong ? entry + risk * 2 : entry - risk * 2;
        const yEntry = series.priceToCoordinate(entry);
        const yStop = series.priceToCoordinate(stop);
        const yTarget = series.priceToCoordinate(target);
        if (yEntry === null || yStop === null || yTarget === null) continue;

        const leftX = Math.min(x1, x2);
        const rightX = Math.max(x2, leftX + 90);
        const bw = rightX - leftX;

        ctx.fillStyle = 'rgba(8, 153, 129, 0.2)';
        ctx.strokeStyle = '#089981';
        ctx.lineWidth = 1;
        ctx.fillRect(leftX, Math.min(yEntry, yTarget), bw, Math.abs(yTarget - yEntry));
        ctx.strokeRect(leftX, Math.min(yEntry, yTarget), bw, Math.abs(yTarget - yEntry));

        ctx.fillStyle = 'rgba(242, 54, 69, 0.2)';
        ctx.strokeStyle = '#f23645';
        ctx.fillRect(leftX, Math.min(yEntry, yStop), bw, Math.abs(yStop - yEntry));
        ctx.strokeRect(leftX, Math.min(yEntry, yStop), bw, Math.abs(yStop - yEntry));

        ctx.fillStyle = '#ffffff';
        ctx.fillText(
          `${isLong ? 'LONG' : 'SHORT'} R:R 1:2 · TP ${formatPrice(target, tSize)}`,
          leftX + 6,
          yEntry - 9,
        );
      }
    }

    // Live hover crosshair guide when a drawing tool is active
    const hover = hoverPointRef.current;
    if (tool !== 'cursor' && hover) {
      ctx.strokeStyle = 'rgba(148, 163, 184, 0.35)';
      ctx.lineWidth = 1;
      ctx.setLineDash([3, 3]);
      ctx.beginPath();
      ctx.moveTo(0, hover.y);
      ctx.lineTo(drawWidth, hover.y);
      ctx.moveTo(hover.x, 0);
      ctx.lineTo(hover.x, mainPaneHeight);
      ctx.stroke();
      ctx.setLineDash([]);

      const label = formatPrice(hover.price, tSize);
      const tw = ctx.measureText(label).width + 10;
      ctx.fillStyle = '#2962ff';
      ctx.fillRect(drawWidth - tw - 2, hover.y - 8, tw, 16);
      ctx.fillStyle = '#ffffff';
      ctx.fillText(label, drawWidth - tw + 3, hover.y);
    }

    ctx.restore();
  }, [projectTimeToX]);

  const renderOverlayRef = useRef(renderOverlay);
  renderOverlayRef.current = renderOverlay;

  // Initialize TradingView Lightweight Charts v5
  useEffect(() => {
    const container = containerRef.current;
    const wrapper = wrapperRef.current;
    if (!container || !wrapper) return;

    const tz = resolveIanaTimeZone(loadSavedTimeZone());

    const chart = createChart(container, {
      layout: {
        background: { type: ColorType.Solid, color: '#0b0e14' },
        textColor: '#868993',
        fontFamily: '"JetBrains Mono", ui-monospace, monospace',
        fontSize: 11,
      },
      grid: {
        vertLines: { color: '#171b26' },
        horzLines: { color: '#171b26' },
      },
      crosshair: {
        mode: CrosshairMode.Normal,
        vertLine: { color: '#3d4354', labelBackgroundColor: '#2962ff' },
        horzLine: { color: '#3d4354', labelBackgroundColor: '#2962ff' },
      },
      localization: {
        timeFormatter: (time: Time) => {
          const unix = unixFromChartTime(time);
          return unix === null ? '' : formatChartTime(unix, tz, true);
        },
      },
      rightPriceScale: {
        borderColor: '#242936',
        scaleMargins: { top: 0.08, bottom: 0.2 },
      },
      timeScale: {
        borderColor: '#242936',
        timeVisible: true,
        secondsVisible: false,
        tickMarkFormatter: (time: Time, tickMarkType: number) => {
          const unix = unixFromChartTime(time);
          return unix === null ? '' : formatTickMark(unix, tickMarkType, tz);
        },
      },
    });

    const candleSeries = chart.addSeries(CandlestickSeries, {
      upColor: '#089981',
      downColor: '#f23645',
      borderVisible: false,
      wickUpColor: '#089981',
      wickDownColor: '#f23645',
    });

    chartRef.current = chart;
    candleSeriesRef.current = candleSeries;

    const scheduleRedraw = () => window.requestAnimationFrame(() => renderOverlayRef.current());
    chart.timeScale().subscribeVisibleLogicalRangeChange(scheduleRedraw);

    // Keep overlay synced while dragging price scale or scrolling wheel
    const onPointerDrag = (e: PointerEvent) => {
      if (e.buttons !== 0) scheduleRedraw();
    };
    wrapper.addEventListener('pointermove', onPointerDrag, { passive: true });
    wrapper.addEventListener('wheel', scheduleRedraw, { passive: true });

    const resizeObserver = new ResizeObserver((entries) => {
      for (const entry of entries) {
        const { width, height } = entry.contentRect;
        if (width > 0 && height > 0) {
          chart.applyOptions({ width, height });
          scheduleRedraw();
        }
      }
    });
    resizeObserver.observe(container);

    return () => {
      chart.timeScale().unsubscribeVisibleLogicalRangeChange(scheduleRedraw);
      wrapper.removeEventListener('pointermove', onPointerDrag);
      wrapper.removeEventListener('wheel', scheduleRedraw);
      resizeObserver.disconnect();
      indicatorSeriesRef.current = [];
      priceLinesRef.current = [];
      candleSeriesRef.current = null;
      chartRef.current = null;
      chart.remove();
    };
  }, []);

  useEffect(() => {
    const chart = chartRef.current;
    if (!chart) return;
    saveTimeZone(timeZoneId);
    chart.applyOptions({
      localization: {
        timeFormatter: (time: Time) => {
          const unix = unixFromChartTime(time);
          return unix === null ? '' : formatChartTime(unix, ianaTimeZone, true);
        },
      },
      timeScale: {
        tickMarkFormatter: (time: Time, tickMarkType: number) => {
          const unix = unixFromChartTime(time);
          return unix === null ? '' : formatTickMark(unix, tickMarkType, ianaTimeZone);
        },
      },
    });
  }, [timeZoneId, ianaTimeZone]);

  useEffect(() => {
    if (!symbol || !candleSeriesRef.current) return;

    let cancelled = false;
    setLoading(true);
    setError(null);

    const precision = Math.max(2, decimalsFromStep(tickSize));
    candleSeriesRef.current.applyOptions({
      priceFormat: {
        type: 'price',
        precision,
        minMove: Math.max(1 / 10 ** precision, tickSize),
      },
    });

    (async () => {
      try {
        const data = await api.instruments.getCandles(symbol, selectedInterval, 200);
        if (cancelled || !candleSeriesRef.current) return;

        const sorted = [...data.candles].sort((a, b) => a.timeUnixSeconds - b.timeUnixSeconds);
        const deduped: MarketCandleDto[] = [];
        for (const bar of sorted) {
          const prev = deduped[deduped.length - 1];
          if (prev && prev.timeUnixSeconds === bar.timeUnixSeconds) {
            deduped[deduped.length - 1] = bar;
          } else {
            deduped.push(bar);
          }
        }

        candlesRef.current = deduped;
        candleSeriesRef.current.setData(
          deduped.map((c) => ({
            time: c.timeUnixSeconds as UTCTimestamp,
            open: c.open,
            high: c.high,
            low: c.low,
            close: c.close,
          })),
        );

        loadedSymbolRef.current = symbol;
        loadedIntervalRef.current = selectedInterval;
        setSource(data.source);
        setCandleVersion((v) => v + 1);
        chartRef.current?.timeScale().fitContent();
        window.requestAnimationFrame(() => renderOverlayRef.current());
      } catch (err) {
        if (!cancelled) {
          setError(err instanceof Error ? err.message : 'Failed to load candlestick data.');
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [symbol, selectedInterval, tickSize]);

  useEffect(() => {
    if (
      !quote ||
      !candleSeriesRef.current ||
      loadedSymbolRef.current !== symbol ||
      loadedIntervalRef.current !== selectedInterval
    ) {
      return;
    }

    const bars = candlesRef.current;
    if (bars.length === 0) return;

    const mid = quoteMidPrice(quote.bidPrice, quote.askPrice);
    if (!Number.isFinite(mid) || mid <= 0) return;

    const tickUnixSec = Math.floor(Date.parse(quote.timestampUtc) / 1000);
    if (!Number.isFinite(tickUnixSec)) return;

    const bucketSec = intervalToSeconds(selectedInterval);
    const barTime = Math.floor(tickUnixSec / bucketSec) * bucketSec;
    const last = bars[bars.length - 1];
    if (barTime < last.timeUnixSeconds) return;

    let updated: MarketCandleDto;
    if (barTime === last.timeUnixSeconds) {
      updated = {
        ...last,
        high: Math.max(last.high, mid),
        low: Math.min(last.low, mid),
        close: mid,
      };
      bars[bars.length - 1] = updated;
    } else {
      updated = {
        timeUnixSeconds: barTime,
        open: last.close,
        high: Math.max(last.close, mid),
        low: Math.min(last.close, mid),
        close: mid,
        volume: 0,
      };
      bars.push(updated);
      setCandleVersion((v) => v + 1);
    }

    candleSeriesRef.current.update({
      time: updated.timeUnixSeconds as UTCTimestamp,
      open: updated.open,
      high: updated.high,
      low: updated.low,
      close: updated.close,
    });
    renderOverlayRef.current();
  }, [quoteMeta?.tickSeq, quote, symbol, selectedInterval]);

  // Render dynamic configurable multi-instance indicators
  useEffect(() => {
    const chart = chartRef.current;
    if (!chart) return;

    for (const s of indicatorSeriesRef.current) {
      try {
        chart.removeSeries(s);
      } catch {
        // ignore
      }
    }
    indicatorSeriesRef.current = [];

    const panesBefore = chart.panes();
    for (let i = panesBefore.length - 1; i >= 1; i--) {
      try {
        chart.removePane(i);
      } catch {
        // ignore
      }
    }

    const bars = candlesRef.current;
    if (bars.length === 0) return;

    const visibleInstances = indicators.filter((i) => i.visible);
    const hasVol = visibleInstances.some((i) => i.type === 'volume');
    chart.priceScale('right').applyOptions({
      scaleMargins: { top: 0.08, bottom: hasVol ? 0.24 : 0.1 },
    });

    const added: ISeriesApi<SeriesType>[] = [];
    const mainPane = chart.panes()[0];

    for (const inst of visibleInstances) {
      if (inst.type === 'volume') {
        const volSeries = chart.addSeries(
          HistogramSeries,
          { priceFormat: { type: 'volume' }, priceScaleId: '' },
          0,
        );
        volSeries.priceScale().applyOptions({ scaleMargins: { top: 0.8, bottom: 0 } });
        volSeries.setData(
          bars.map((c) => ({
            time: c.timeUnixSeconds as UTCTimestamp,
            value: c.volume,
            color: c.close >= c.open ? 'rgba(8, 153, 129, 0.35)' : 'rgba(242, 54, 69, 0.35)',
          })),
        );
        added.push(volSeries);
      } else if (inst.type === 'ema') {
        const series = chart.addSeries(
          LineSeries,
          { color: inst.color, lineWidth: 1, priceLineVisible: false, lastValueVisible: false },
          0,
        );
        series.setData(
          computeEma(bars, inst.period ?? 20).map((p) => ({
            time: p.time as UTCTimestamp,
            value: p.value,
          })),
        );
        added.push(series);
      } else if (inst.type === 'sma') {
        const series = chart.addSeries(
          LineSeries,
          { color: inst.color, lineWidth: 1, priceLineVisible: false, lastValueVisible: false },
          0,
        );
        series.setData(
          computeSma(bars, inst.period ?? 50).map((p) => ({
            time: p.time as UTCTimestamp,
            value: p.value,
          })),
        );
        added.push(series);
      } else if (inst.type === 'vwap') {
        const series = chart.addSeries(
          LineSeries,
          {
            color: inst.color,
            lineWidth: 2,
            lineStyle: LineStyle.Dashed,
            priceLineVisible: false,
            lastValueVisible: false,
          },
          0,
        );
        series.setData(
          computeVwap(bars).map((p) => ({ time: p.time as UTCTimestamp, value: p.value })),
        );
        added.push(series);
      } else if (inst.type === 'bb') {
        const bands = computeBollingerBands(bars, inst.period ?? 20, inst.stdDev ?? 2);
        const upper = chart.addSeries(
          LineSeries,
          { color: inst.color, lineWidth: 1, priceLineVisible: false, lastValueVisible: false },
          0,
        );
        const midLine = chart.addSeries(
          LineSeries,
          {
            color: 'rgba(148, 163, 184, 0.65)',
            lineWidth: 1,
            lineStyle: LineStyle.Dotted,
            priceLineVisible: false,
            lastValueVisible: false,
          },
          0,
        );
        const lower = chart.addSeries(
          LineSeries,
          { color: inst.color, lineWidth: 1, priceLineVisible: false, lastValueVisible: false },
          0,
        );
        upper.setData(bands.upper.map((p) => ({ time: p.time as UTCTimestamp, value: p.value })));
        midLine.setData(bands.middle.map((p) => ({ time: p.time as UTCTimestamp, value: p.value })));
        lower.setData(bands.lower.map((p) => ({ time: p.time as UTCTimestamp, value: p.value })));
        added.push(upper, midLine, lower);
      } else if (inst.type === 'rsi') {
        const paneIdx = chart.panes().length;
        const series = chart.addSeries(
          LineSeries,
          { color: inst.color, lineWidth: 1, priceLineVisible: false, lastValueVisible: true },
          paneIdx,
        );
        series.setData(
          computeRsi(bars, inst.period ?? 14).map((p) => ({
            time: p.time as UTCTimestamp,
            value: p.value,
          })),
        );
        const ob = inst.overbought ?? 70;
        const os = inst.oversold ?? 30;
        series.createPriceLine({
          price: ob,
          color: 'rgba(242, 54, 69, 0.5)',
          lineWidth: 1,
          lineStyle: LineStyle.Dashed,
          axisLabelVisible: false,
          title: String(ob),
        });
        series.createPriceLine({
          price: os,
          color: 'rgba(8, 153, 129, 0.5)',
          lineWidth: 1,
          lineStyle: LineStyle.Dashed,
          axisLabelVisible: false,
          title: String(os),
        });
        chart.panes()[paneIdx]?.setStretchFactor(0.24);
        added.push(series);
      } else if (inst.type === 'macd') {
        const paneIdx = chart.panes().length;
        const macdData = computeMacd(
          bars,
          inst.fastPeriod ?? 12,
          inst.slowPeriod ?? 26,
          inst.signalPeriod ?? 9,
        );
        const hist = chart.addSeries(
          HistogramSeries,
          { priceLineVisible: false, lastValueVisible: false },
          paneIdx,
        );
        const macdLine = chart.addSeries(
          LineSeries,
          { color: inst.color, lineWidth: 1, priceLineVisible: false, lastValueVisible: true },
          paneIdx,
        );
        const sigLine = chart.addSeries(
          LineSeries,
          { color: '#f59e0b', lineWidth: 1, priceLineVisible: false, lastValueVisible: false },
          paneIdx,
        );
        hist.setData(
          macdData.histogram.map((p) => ({
            time: p.time as UTCTimestamp,
            value: p.value,
            color: p.color,
          })),
        );
        macdLine.setData(macdData.macd.map((p) => ({ time: p.time as UTCTimestamp, value: p.value })));
        sigLine.setData(macdData.signal.map((p) => ({ time: p.time as UTCTimestamp, value: p.value })));
        chart.panes()[paneIdx]?.setStretchFactor(0.24);
        added.push(hist, macdLine, sigLine);
      }
    }

    if (mainPane && chart.panes().length > 1) {
      mainPane.setStretchFactor(1);
    }

    indicatorSeriesRef.current = added;
    window.requestAnimationFrame(() => renderOverlayRef.current());
  }, [indicators, candleVersion]);

  useEffect(() => {
    renderOverlay();
  }, [drawings, draftStart, draftCurrent, hoverPoint, activeTool, renderOverlay]);

  useEffect(() => {
    const series = candleSeriesRef.current;
    if (!series) return;

    for (const line of priceLinesRef.current) series.removePriceLine(line);
    priceLinesRef.current = [];
    if (!symbol) return;

    const position = portfolio?.openPositions.find((p) => p.symbol === symbol && p.netQuantity !== 0);
    if (position) {
      priceLinesRef.current.push(
        series.createPriceLine({
          price: position.averageEntryPrice,
          color: position.side === 'Long' ? '#089981' : '#f23645',
          lineWidth: 1,
          lineStyle: LineStyle.Dashed,
          axisLabelVisible: true,
          title: `${position.side.toUpperCase()} ${position.leverage}x · ${formatQuantity(position.absoluteQuantity, selectedInstrument?.lotSize)}`,
        }),
      );

      if (position.liquidationPrice !== null && position.liquidationPrice > 0) {
        priceLinesRef.current.push(
          series.createPriceLine({
            price: position.liquidationPrice,
            color: '#f59e0b',
            lineWidth: 1,
            lineStyle: LineStyle.LargeDashed,
            axisLabelVisible: true,
            title: 'LIQ PRICE',
          }),
        );
      }
    }

    for (const order of activeOrders) {
      if (order.symbol !== symbol) continue;
      const targetPrice =
        order.type === 'StopLoss' ? order.stopPrice : order.type === 'Limit' ? order.limitPrice : null;
      if (targetPrice === null || targetPrice <= 0) continue;

      priceLinesRef.current.push(
        series.createPriceLine({
          price: targetPrice,
          color: order.type === 'StopLoss' ? '#f59e0b' : order.side === 'Buy' ? '#089981' : '#f23645',
          lineWidth: 1,
          lineStyle: LineStyle.Dotted,
          axisLabelVisible: true,
          title: `${order.side.toUpperCase()} ${order.type === 'StopLoss' ? 'STOP' : 'LMT'}`,
        }),
      );
    }
  }, [symbol, portfolio?.openPositions, activeOrders, selectedInstrument?.lotSize]);

  // Overlay canvas pointer interactions
  const pointFromEvent = (e: React.PointerEvent<HTMLCanvasElement>) => {
    const canvas = overlayCanvasRef.current;
    const series = candleSeriesRef.current;
    if (!canvas || !series) return null;
    const rect = canvas.getBoundingClientRect();
    const x = e.clientX - rect.left;
    const y = e.clientY - rect.top;
    const price = series.coordinateToPrice(y);
    const time = unprojectXToTime(x);
    if (price === null || time === null || !Number.isFinite(price)) return null;
    return { x, y, time, price };
  };

  const handleCanvasPointerDown = (e: React.PointerEvent<HTMLCanvasElement>) => {
    if (activeTool === 'cursor' || e.button !== 0) return;
    e.preventDefault();
    e.stopPropagation();
    const pt = pointFromEvent(e);
    if (!pt) return;

    if (activeTool === 'hline') {
      persistDrawings((prev) => [
        ...prev,
        { id: createDrawingId(), type: 'hline', price: pt.price, color: '#60a5fa' },
      ]);
      setActiveTool('cursor');
      setHoverPoint(null);
      return;
    }

    if (!draftStart) {
      setDraftStart({ time: pt.time, price: pt.price });
      setDraftCurrent({ time: pt.time, price: pt.price });
      return;
    }

    const color =
      activeTool === 'longBox'
        ? '#089981'
        : activeTool === 'shortBox'
          ? '#f23645'
          : activeTool === 'fib'
            ? '#f59e0b'
            : '#60a5fa';

    persistDrawings((prev) => [
      ...prev,
      { id: createDrawingId(), type: activeTool, p1: draftStart, p2: { time: pt.time, price: pt.price }, color },
    ]);
    setDraftStart(null);
    setDraftCurrent(null);
    setHoverPoint(null);
    setActiveTool('cursor');
  };

  const handleCanvasPointerMove = (e: React.PointerEvent<HTMLCanvasElement>) => {
    if (activeTool === 'cursor') return;
    const pt = pointFromEvent(e);
    if (!pt) return;
    setHoverPoint({ x: pt.x, y: pt.y, price: pt.price });
    if (draftStart && activeTool !== 'hline') {
      setDraftCurrent({ time: pt.time, price: pt.price });
    }
  };

  const handleAddIndicator = (type: IndicatorType, overrides?: Partial<IndicatorInstance>) => {
    setIndicators((prev) => {
      if (!canAddIndicator(prev, type).allowed) return prev;
      return [...prev, createIndicatorInstance(type, prev.length, overrides)];
    });
  };

  const handleUpdateIndicator = (instanceId: string, patch: Partial<IndicatorInstance>) => {
    setIndicators((prev) =>
      prev.map((item) => (item.instanceId === instanceId ? { ...item, ...patch } : item)),
    );
  };

  const handleRemoveIndicator = (instanceId: string) => {
    setIndicators((prev) => prev.filter((item) => item.instanceId !== instanceId));
    if (editingIndicatorId === instanceId) setEditingIndicatorId(null);
  };

  const markPrice = quote ? quote.markPrice || quoteMidPrice(quote.bidPrice, quote.askPrice) : null;

  return (
    <section className="flex h-full min-h-[340px] flex-col bg-[#0b0e14]">
      {/* Top Toolbar */}
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-[#242936] bg-[#131722] px-3 py-1.5">
        <div className="flex flex-wrap items-center gap-3">
          <div className="flex items-center gap-2">
            <h1 className="font-mono text-sm font-bold text-white">
              {selectedInstrument?.symbol ?? '—'}
            </h1>
            <span className="rounded bg-amber-500/15 px-1.5 py-0.5 text-[9px] font-semibold text-amber-300 uppercase">
              Perp
            </span>
            {source && (
              <span className="inline-flex items-center gap-1 rounded-full bg-emerald-500/15 px-2 py-0.5 text-[10px] font-medium text-emerald-300">
                <Radio className="h-2.5 w-2.5" />
                {source}
              </span>
            )}
          </div>

          {quote && (
            <div className="hidden items-center gap-3 border-l border-[#242936] pl-3 font-mono text-[11px] tabular-nums xl:flex">
              <Stat label="Mark" value={formatPrice(markPrice, tickSize)} valueClass="text-amber-300 font-semibold" />
              <Stat label="Bid" value={formatPrice(quote.bidPrice, tickSize)} valueClass="text-[#f23645]" />
              <Stat label="Ask" value={formatPrice(quote.askPrice, tickSize)} valueClass="text-[#089981]" />
              {quote.fundingRate !== null && quote.fundingRate !== undefined && (
                <Stat
                  label="Funding"
                  value={`${(quote.fundingRate * 100).toFixed(4)}%`}
                  valueClass={quote.fundingRate >= 0 ? 'text-amber-300' : 'text-sky-300'}
                />
              )}
            </div>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={() => setIndicatorModalOpen(true)}
            className="inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-2.5 py-1 text-[11px] font-medium text-[#d1d4dc] transition hover:border-[#2962ff]/60 hover:text-white"
          >
            <Layers className="h-3.5 w-3.5 text-[#6694ff]" />
            <span>Indicators</span>
            <span className="rounded bg-[#2962ff]/20 px-1 font-mono text-[10px] text-[#7aa2ff]">
              {indicators.length}/{MAX_TOTAL_INDICATORS}
            </span>
          </button>

          <div className="relative flex items-center rounded-md border border-[#2e3446] bg-[#1e222d] px-2 py-1 text-[11px] text-[#d1d4dc]">
            <Clock className="mr-1.5 h-3 w-3 shrink-0 text-[#868993]" />
            <select
              value={timeZoneId}
              onChange={(e) => setTimeZoneId(e.target.value)}
              aria-label="Chart timezone"
              className="cursor-pointer bg-transparent font-mono text-[11px] text-[#d1d4dc] outline-none"
            >
              {TIMEZONE_PRESETS.map((tz) => (
                <option key={tz.id} value={tz.id} className="bg-[#131722] text-white">
                  {tz.label}
                </option>
              ))}
            </select>
          </div>

          <div className="flex items-center gap-0.5 rounded-md bg-[#0b0e14] p-0.5">
            <BarChart3 className="mx-1 h-3.5 w-3.5 text-[#868993]" />
            {INTERVALS.map((interval) => (
              <button
                key={interval}
                type="button"
                onClick={() => setSelectedInterval(interval)}
                className={`cursor-pointer rounded px-1.5 py-0.5 font-mono text-[11px] font-medium transition ${
                  selectedInterval === interval
                    ? 'bg-[#2962ff] text-white'
                    : 'text-[#868993] hover:bg-[#1e222d] hover:text-white'
                }`}
              >
                {interval}
              </button>
            ))}
          </div>
        </div>
      </div>

      {/* Main Body: Left Drawing Rail + Chart Canvas */}
      <div className="relative flex min-h-0 flex-1">
        <DrawingToolbar
          activeTool={activeTool}
          onSelectTool={(tool) => {
            setActiveTool(tool);
            setDraftStart(null);
            setDraftCurrent(null);
            setHoverPoint(null);
          }}
          drawingsCount={drawings.length}
          onUndo={() => persistDrawings((prev) => prev.slice(0, -1))}
          onClearAll={() => persistDrawings(() => [])}
        />

        <div ref={wrapperRef} className="relative min-w-0 flex-1 overflow-hidden">
          <div ref={containerRef} className="absolute inset-0 h-full w-full" />

          {/* Drawing Overlay Canvas strictly above lightweight-charts internal canvases (z-20) */}
          <canvas
            ref={overlayCanvasRef}
            onPointerDown={handleCanvasPointerDown}
            onPointerMove={handleCanvasPointerMove}
            onPointerLeave={() => setHoverPoint(null)}
            className={`absolute inset-0 z-20 h-full w-full ${
              activeTool === 'cursor'
                ? 'pointer-events-none'
                : 'pointer-events-auto cursor-crosshair touch-none'
            }`}
          />

          {/* Floating Indicator Legend & Drawings Chip (z-30) */}
          <div className="pointer-events-none absolute top-2 left-2 z-30 flex flex-col gap-1">
            <div className="flex flex-wrap items-center gap-1">
              {indicators.map((inst) => (
                <div
                  key={inst.instanceId}
                  className={`pointer-events-auto inline-flex items-center gap-1 rounded border border-[#242936] bg-[#131722]/90 px-1.5 py-0.5 font-mono text-[10px] backdrop-blur-xs ${
                    inst.visible ? 'text-[#d1d4dc]' : 'text-[#686d78] line-through'
                  }`}
                >
                  <span
                    className="h-1.5 w-1.5 rounded-full"
                    style={{ backgroundColor: inst.color, opacity: inst.visible ? 1 : 0.35 }}
                  />
                  <span>{formatIndicatorTitle(inst)}</span>
                  <button
                    type="button"
                    onClick={() => handleUpdateIndicator(inst.instanceId, { visible: !inst.visible })}
                    className="cursor-pointer rounded p-0.5 text-[#868993] hover:text-white"
                    title={inst.visible ? 'Hide' : 'Show'}
                  >
                    {inst.visible ? <Eye className="h-2.5 w-2.5" /> : <EyeOff className="h-2.5 w-2.5" />}
                  </button>
                  {inst.type !== 'volume' && (
                    <button
                      type="button"
                      onClick={() => setEditingIndicatorId(inst.instanceId)}
                      className="cursor-pointer rounded p-0.5 text-[#868993] hover:text-[#6694ff]"
                      title="Settings"
                    >
                      <Settings2 className="h-2.5 w-2.5" />
                    </button>
                  )}
                  <button
                    type="button"
                    onClick={() => handleRemoveIndicator(inst.instanceId)}
                    className="cursor-pointer rounded p-0.5 text-[#868993] hover:text-rose-300"
                    title="Remove"
                  >
                    <X className="h-2.5 w-2.5" />
                  </button>
                </div>
              ))}

              {drawings.length > 0 && (
                <div className="pointer-events-auto relative">
                  <button
                    type="button"
                    onClick={() => setDrawingsPopoverOpen((o) => !o)}
                    className="inline-flex cursor-pointer items-center gap-1 rounded border border-[#2962ff]/40 bg-[#131722]/90 px-1.5 py-0.5 font-mono text-[10px] text-[#7aa2ff] hover:text-white"
                  >
                    Drawings ({drawings.length})
                  </button>
                  {drawingsPopoverOpen && (
                    <div className="absolute top-6 left-0 z-40 w-48 rounded-lg border border-[#2e3446] bg-[#131722] p-1.5 shadow-xl">
                      <div className="mb-1 flex items-center justify-between px-1.5 text-[10px] font-semibold text-[#868993] uppercase">
                        <span>Saved ({symbol})</span>
                        <button
                          type="button"
                          onClick={() => {
                            persistDrawings(() => []);
                            setDrawingsPopoverOpen(false);
                          }}
                          className="cursor-pointer text-rose-400 hover:text-rose-300"
                        >
                          Clear
                        </button>
                      </div>
                      <div className="max-h-40 space-y-0.5 overflow-y-auto">
                        {drawings.map((d) => (
                          <div
                            key={d.id}
                            className="flex items-center justify-between rounded px-1.5 py-1 font-mono text-[10px] text-[#d1d4dc] hover:bg-[#1e222d]"
                          >
                            <span className="truncate">{drawingLabel(d)}</span>
                            <button
                              type="button"
                              onClick={() => persistDrawings((prev) => prev.filter((item) => item.id !== d.id))}
                              className="cursor-pointer text-[#868993] hover:text-rose-300"
                            >
                              <Trash2 className="h-3 w-3" />
                            </button>
                          </div>
                        ))}
                      </div>
                    </div>
                  )}
                </div>
              )}
            </div>

            {activeTool !== 'cursor' && (
              <div className="inline-flex w-fit items-center gap-1.5 rounded border border-[#2962ff]/50 bg-[#2962ff]/20 px-2 py-0.5 text-[10px] font-medium text-[#9cb8ff]">
                {activeTool === 'hline'
                  ? 'Click chart to place horizontal line'
                  : draftStart
                    ? 'Click second point to finish (Esc cancels)'
                    : 'Click first point on chart (Esc cancels)'}
              </div>
            )}
          </div>

          {loading && (
            <div className="pointer-events-none absolute inset-0 z-30 flex items-center justify-center bg-[#0b0e14]/60 backdrop-blur-[1px]">
              <div className="rounded-md border border-[#242936] bg-[#131722] px-3 py-1.5 text-xs text-[#a5aab5]">
                Loading {symbol} {selectedInterval} candles…
              </div>
            </div>
          )}

          {error && (
            <div className="absolute inset-0 z-30 flex items-center justify-center bg-[#0b0e14]/80 p-4">
              <div className="max-w-sm rounded-md border border-rose-500/30 bg-rose-500/10 p-3 text-center text-xs text-rose-300">
                {error}
              </div>
            </div>
          )}
        </div>
      </div>

      <IndicatorManagerModal
        open={indicatorModalOpen}
        onClose={() => setIndicatorModalOpen(false)}
        instances={indicators}
        onAddIndicator={handleAddIndicator}
        onRemoveIndicator={handleRemoveIndicator}
        onEditIndicator={(inst) => {
          setIndicatorModalOpen(false);
          setEditingIndicatorId(inst.instanceId);
        }}
      />

      <IndicatorSettingsModal
        instance={editingIndicator}
        onClose={() => setEditingIndicatorId(null)}
        onUpdate={handleUpdateIndicator}
      />
    </section>
  );
}

function Stat({ label, value, valueClass }: { label: string; value: string; valueClass: string }) {
  return (
    <div className="flex flex-col leading-tight">
      <span className="text-[9px] text-[#868993] uppercase">{label}</span>
      <span className={valueClass}>{value}</span>
    </div>
  );
}
