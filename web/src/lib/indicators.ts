import type { MarketCandleDto } from '../types/api';

export type IndicatorType = 'volume' | 'ema' | 'sma' | 'bb' | 'vwap' | 'rsi' | 'macd';

export interface IndicatorInstance {
  instanceId: string;
  type: IndicatorType;
  visible: boolean;
  color: string;
  period?: number;
  stdDev?: number;
  fastPeriod?: number;
  slowPeriod?: number;
  signalPeriod?: number;
  overbought?: number;
  oversold?: number;
}

export const MAX_TOTAL_INDICATORS = 6;
export const MAX_OSCILLATOR_PANES = 2;

export const MAX_PER_TYPE: Record<IndicatorType, number> = {
  volume: 1,
  vwap: 1,
  bb: 1,
  rsi: 1,
  macd: 1,
  ema: 3,
  sma: 3,
};

export function canAddIndicator(
  instances: IndicatorInstance[],
  type: IndicatorType,
): { allowed: boolean; reason?: string } {
  if (instances.length >= MAX_TOTAL_INDICATORS) {
    return { allowed: false, reason: `Limit ${MAX_TOTAL_INDICATORS}/${MAX_TOTAL_INDICATORS}` };
  }

  const tpl = INDICATOR_TEMPLATES.find((t) => t.type === type);
  const currentOfType = instances.filter((i) => i.type === type).length;
  const maxForType = MAX_PER_TYPE[type];
  if (currentOfType >= maxForType) {
    return { allowed: false, reason: `Max ${maxForType} ${type.toUpperCase()}` };
  }

  if (tpl?.category === 'oscillator') {
    const oscCount = instances.filter(
      (i) => INDICATOR_TEMPLATES.find((t) => t.type === i.type)?.category === 'oscillator',
    ).length;
    if (oscCount >= MAX_OSCILLATOR_PANES) {
      return { allowed: false, reason: `Max ${MAX_OSCILLATOR_PANES} panes` };
    }
  }

  return { allowed: true };
}

export interface IndicatorTemplate {
  type: IndicatorType;
  label: string;
  category: 'overlay' | 'oscillator';
  description: string;
  allowMultiple: boolean;
  defaultColor: string;
}

export const INDICATOR_PALETTE = [
  '#38bdf8',
  '#f59e0b',
  '#a78bfa',
  '#ec4899',
  '#22d3ee',
  '#4ade80',
  '#fb7185',
  '#60a5fa',
  '#eab308',
];

export const INDICATOR_TEMPLATES: IndicatorTemplate[] = [
  {
    type: 'volume',
    label: 'Volume Histogram',
    category: 'overlay',
    description: 'Candle trading volume bars inside the main chart.',
    allowMultiple: false,
    defaultColor: '#089981',
  },
  {
    type: 'ema',
    label: 'EMA (Exponential Moving Average)',
    category: 'overlay',
    description: 'Add one or more EMAs with any custom length (e.g. 9, 21, 50, 200).',
    allowMultiple: true,
    defaultColor: '#38bdf8',
  },
  {
    type: 'sma',
    label: 'SMA (Simple Moving Average)',
    category: 'overlay',
    description: 'Add one or more SMAs with any custom length (e.g. 20, 50, 100, 200).',
    allowMultiple: true,
    defaultColor: '#a78bfa',
  },
  {
    type: 'bb',
    label: 'Bollinger Bands',
    category: 'overlay',
    description: 'Configurable moving average with ± standard deviation envelopes.',
    allowMultiple: true,
    defaultColor: '#60a5fa',
  },
  {
    type: 'vwap',
    label: 'VWAP (Daily)',
    category: 'overlay',
    description: 'Volume Weighted Average Price anchored per UTC day.',
    allowMultiple: false,
    defaultColor: '#eab308',
  },
  {
    type: 'rsi',
    label: 'RSI (Relative Strength Index)',
    category: 'oscillator',
    description: 'Configurable length and overbought/oversold levels.',
    allowMultiple: true,
    defaultColor: '#c084fc',
  },
  {
    type: 'macd',
    label: 'MACD',
    category: 'oscillator',
    description: 'Configurable Fast, Slow, and Signal periods with histogram.',
    allowMultiple: true,
    defaultColor: '#22d3ee',
  },
];

export interface IndicatorPoint {
  time: number;
  value: number;
}

export function createDefaultIndicators(): IndicatorInstance[] {
  return [
    {
      instanceId: 'vol-default',
      type: 'volume',
      visible: true,
      color: '#089981',
    },
  ];
}

export function createIndicatorInstance(
  type: IndicatorType,
  existingCount: number,
  overrides?: Partial<IndicatorInstance>,
): IndicatorInstance {
  const color = INDICATOR_PALETTE[existingCount % INDICATOR_PALETTE.length];
  const instanceId = `${type}-${Date.now()}-${Math.random().toString(16).slice(2, 6)}`;

  switch (type) {
    case 'volume':
      return { instanceId, type, visible: true, color: '#089981', ...overrides };
    case 'ema':
      return { instanceId, type, visible: true, color, period: 20, ...overrides };
    case 'sma':
      return { instanceId, type, visible: true, color, period: 50, ...overrides };
    case 'bb':
      return { instanceId, type, visible: true, color: '#60a5fa', period: 20, stdDev: 2, ...overrides };
    case 'vwap':
      return { instanceId, type, visible: true, color: '#eab308', ...overrides };
    case 'rsi':
      return {
        instanceId,
        type,
        visible: true,
        color: '#c084fc',
        period: 14,
        overbought: 70,
        oversold: 30,
        ...overrides,
      };
    case 'macd':
      return {
        instanceId,
        type,
        visible: true,
        color: '#22d3ee',
        fastPeriod: 12,
        slowPeriod: 26,
        signalPeriod: 9,
        ...overrides,
      };
  }
}

export function formatIndicatorTitle(inst: IndicatorInstance): string {
  switch (inst.type) {
    case 'volume':
      return 'Volume';
    case 'ema':
      return `EMA (${inst.period ?? 20})`;
    case 'sma':
      return `SMA (${inst.period ?? 50})`;
    case 'bb':
      return `BB (${inst.period ?? 20}, ${inst.stdDev ?? 2})`;
    case 'vwap':
      return 'VWAP';
    case 'rsi':
      return `RSI (${inst.period ?? 14})`;
    case 'macd':
      return `MACD (${inst.fastPeriod ?? 12}, ${inst.slowPeriod ?? 26}, ${inst.signalPeriod ?? 9})`;
  }
}

function clampPeriod(value: number | undefined, fallback: number, min = 1, max = 500): number {
  if (!value || !Number.isFinite(value)) return fallback;
  return Math.max(min, Math.min(max, Math.floor(value)));
}

export function computeSma(candles: MarketCandleDto[], rawPeriod: number): IndicatorPoint[] {
  const period = clampPeriod(rawPeriod, 20);
  if (candles.length < period) return [];
  const result: IndicatorPoint[] = [];
  let sum = 0;

  for (let i = 0; i < candles.length; i++) {
    sum += candles[i].close;
    if (i >= period) sum -= candles[i - period].close;
    if (i >= period - 1) result.push({ time: candles[i].timeUnixSeconds, value: sum / period });
  }
  return result;
}

export function computeEma(candles: MarketCandleDto[], rawPeriod: number): IndicatorPoint[] {
  const period = clampPeriod(rawPeriod, 20);
  if (candles.length < period) return [];
  const k = 2 / (period + 1);
  const result: IndicatorPoint[] = [];

  let sum = 0;
  for (let i = 0; i < period; i++) sum += candles[i].close;
  let ema = sum / period;
  result.push({ time: candles[period - 1].timeUnixSeconds, value: ema });

  for (let i = period; i < candles.length; i++) {
    ema = candles[i].close * k + ema * (1 - k);
    result.push({ time: candles[i].timeUnixSeconds, value: ema });
  }
  return result;
}

export function computeBollingerBands(
  candles: MarketCandleDto[],
  rawPeriod = 20,
  rawMultiplier = 2,
): { upper: IndicatorPoint[]; middle: IndicatorPoint[]; lower: IndicatorPoint[] } {
  const period = clampPeriod(rawPeriod, 20, 2, 200);
  const multiplier = Number.isFinite(rawMultiplier) && rawMultiplier > 0 ? rawMultiplier : 2;
  const upper: IndicatorPoint[] = [];
  const middle: IndicatorPoint[] = [];
  const lower: IndicatorPoint[] = [];
  if (candles.length < period) return { upper, middle, lower };

  for (let i = period - 1; i < candles.length; i++) {
    let sum = 0;
    for (let j = i - period + 1; j <= i; j++) sum += candles[j].close;
    const mean = sum / period;

    let sqDiff = 0;
    for (let j = i - period + 1; j <= i; j++) {
      const diff = candles[j].close - mean;
      sqDiff += diff * diff;
    }
    const stdDev = Math.sqrt(sqDiff / period);
    const time = candles[i].timeUnixSeconds;
    middle.push({ time, value: mean });
    upper.push({ time, value: mean + multiplier * stdDev });
    lower.push({ time, value: mean - multiplier * stdDev });
  }
  return { upper, middle, lower };
}

export function computeVwap(candles: MarketCandleDto[]): IndicatorPoint[] {
  if (candles.length === 0) return [];
  const result: IndicatorPoint[] = [];
  let currentDay = -1;
  let cumulativePv = 0;
  let cumulativeVol = 0;

  for (const bar of candles) {
    const dayBucket = Math.floor(bar.timeUnixSeconds / 86400);
    if (dayBucket !== currentDay) {
      currentDay = dayBucket;
      cumulativePv = 0;
      cumulativeVol = 0;
    }
    const typicalPrice = (bar.high + bar.low + bar.close) / 3;
    const vol = Math.max(bar.volume, 0);
    cumulativePv += typicalPrice * vol;
    cumulativeVol += vol;
    if (cumulativeVol > 0) {
      result.push({ time: bar.timeUnixSeconds, value: cumulativePv / cumulativeVol });
    }
  }
  return result;
}

export function computeRsi(candles: MarketCandleDto[], rawPeriod = 14): IndicatorPoint[] {
  const period = clampPeriod(rawPeriod, 14, 2, 100);
  if (candles.length <= period) return [];
  const result: IndicatorPoint[] = [];

  let gainSum = 0;
  let lossSum = 0;
  for (let i = 1; i <= period; i++) {
    const change = candles[i].close - candles[i - 1].close;
    if (change > 0) gainSum += change;
    else lossSum -= change;
  }

  let avgGain = gainSum / period;
  let avgLoss = lossSum / period;
  result.push({
    time: candles[period].timeUnixSeconds,
    value: avgLoss === 0 ? 100 : 100 - 100 / (1 + avgGain / avgLoss),
  });

  for (let i = period + 1; i < candles.length; i++) {
    const change = candles[i].close - candles[i - 1].close;
    const gain = change > 0 ? change : 0;
    const loss = change < 0 ? -change : 0;
    avgGain = (avgGain * (period - 1) + gain) / period;
    avgLoss = (avgLoss * (period - 1) + loss) / period;
    result.push({
      time: candles[i].timeUnixSeconds,
      value: avgLoss === 0 ? 100 : 100 - 100 / (1 + avgGain / avgLoss),
    });
  }
  return result;
}

export function computeMacd(
  candles: MarketCandleDto[],
  rawFast = 12,
  rawSlow = 26,
  rawSignal = 9,
): {
  macd: IndicatorPoint[];
  signal: IndicatorPoint[];
  histogram: { time: number; value: number; color: string }[];
} {
  const fastPeriod = clampPeriod(rawFast, 12, 2, 100);
  const slowPeriod = clampPeriod(rawSlow, 26, fastPeriod + 1, 200);
  const signalPeriod = clampPeriod(rawSignal, 9, 2, 100);

  const fast = computeEma(candles, fastPeriod);
  const slow = computeEma(candles, slowPeriod);
  if (fast.length === 0 || slow.length === 0) return { macd: [], signal: [], histogram: [] };

  const fastByTime = new Map<number, number>();
  for (const pt of fast) fastByTime.set(pt.time, pt.value);

  const macd: IndicatorPoint[] = [];
  for (const pt of slow) {
    const f = fastByTime.get(pt.time);
    if (f !== undefined) macd.push({ time: pt.time, value: f - pt.value });
  }
  if (macd.length < signalPeriod) return { macd, signal: [], histogram: [] };

  const k = 2 / (signalPeriod + 1);
  let sum = 0;
  for (let i = 0; i < signalPeriod; i++) sum += macd[i].value;
  let sig = sum / signalPeriod;

  const firstDiff = macd[signalPeriod - 1].value - sig;
  const signal: IndicatorPoint[] = [{ time: macd[signalPeriod - 1].time, value: sig }];
  const histogram = [
    {
      time: macd[signalPeriod - 1].time,
      value: firstDiff,
      color: firstDiff >= 0 ? 'rgba(8, 153, 129, 0.7)' : 'rgba(242, 54, 69, 0.7)',
    },
  ];

  for (let i = signalPeriod; i < macd.length; i++) {
    sig = macd[i].value * k + sig * (1 - k);
    const diff = macd[i].value - sig;
    signal.push({ time: macd[i].time, value: sig });
    histogram.push({
      time: macd[i].time,
      value: diff,
      color: diff >= 0 ? 'rgba(8, 153, 129, 0.7)' : 'rgba(242, 54, 69, 0.7)',
    });
  }
  return { macd, signal, histogram };
}
