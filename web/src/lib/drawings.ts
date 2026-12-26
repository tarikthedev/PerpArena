import { createDefaultIndicators, type IndicatorInstance } from './indicators';

export type DrawingTool =
  | 'cursor'
  | 'trendline'
  | 'hline'
  | 'range'
  | 'fib'
  | 'longBox'
  | 'shortBox';

export interface DrawingPoint {
  time: number;
  price: number;
}

export type ChartDrawing =
  | {
      id: string;
      type: 'hline';
      price: number;
      color: string;
    }
  | {
      id: string;
      type: 'trendline' | 'range' | 'fib' | 'longBox' | 'shortBox';
      p1: DrawingPoint;
      p2: DrawingPoint;
      color: string;
    };

export interface TimezonePreset {
  id: string;
  label: string;
}

export const TIMEZONE_PRESETS: TimezonePreset[] = [
  { id: 'America/New_York', label: 'New York (ET)' },
  { id: 'Europe/Istanbul', label: 'Istanbul (TRT)' },
  { id: 'UTC', label: 'UTC' },
  { id: 'Europe/London', label: 'London (GMT/BST)' },
  { id: 'Asia/Tokyo', label: 'Tokyo (JST)' },
  { id: 'LOCAL', label: 'Browser Local' },
];

export const DEFAULT_TIMEZONE = 'America/New_York';

const TZ_STORAGE_KEY = 'perparena.chart.timezone.v1';

export function resolveIanaTimeZone(id: string): string {
  if (id === 'LOCAL') {
    try {
      return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
    } catch {
      return 'UTC';
    }
  }
  return id;
}

export function loadSavedTimeZone(): string {
  try {
    const raw = localStorage.getItem(TZ_STORAGE_KEY);
    if (raw && TIMEZONE_PRESETS.some((p) => p.id === raw)) {
      return raw;
    }
  } catch {
    // ignore storage errors
  }
  return DEFAULT_TIMEZONE;
}

export function saveTimeZone(id: string): void {
  try {
    localStorage.setItem(TZ_STORAGE_KEY, id);
  } catch {
    // ignore storage errors
  }
}

export function formatChartTime(unixSeconds: number, ianaTz: string, includeDate = true): string {
  const date = new Date(unixSeconds * 1000);
  if (Number.isNaN(date.getTime())) return '';
  try {
    return new Intl.DateTimeFormat('en-US', {
      timeZone: ianaTz,
      ...(includeDate ? { month: 'short', day: '2-digit' } : {}),
      hour: '2-digit',
      minute: '2-digit',
      hour12: false,
    }).format(date);
  } catch {
    return date.toISOString().slice(11, 16);
  }
}

// TickMarkType enum values from lightweight-charts v5:
// 0 = Year, 1 = Month, 2 = DayOfMonth, 3 = Time, 4 = TimeWithSeconds
export function formatTickMark(unixSeconds: number, tickMarkType: number, ianaTz: string): string {
  const date = new Date(unixSeconds * 1000);
  if (Number.isNaN(date.getTime())) return '';

  try {
    switch (tickMarkType) {
      case 0:
        return new Intl.DateTimeFormat('en-US', { timeZone: ianaTz, year: 'numeric' }).format(date);
      case 1:
        return new Intl.DateTimeFormat('en-US', { timeZone: ianaTz, month: 'short' }).format(date);
      case 2:
        return new Intl.DateTimeFormat('en-US', {
          timeZone: ianaTz,
          month: 'short',
          day: '2-digit',
        }).format(date);
      case 4:
        return new Intl.DateTimeFormat('en-US', {
          timeZone: ianaTz,
          hour: '2-digit',
          minute: '2-digit',
          second: '2-digit',
          hour12: false,
        }).format(date);
      case 3:
      default:
        return new Intl.DateTimeFormat('en-US', {
          timeZone: ianaTz,
          hour: '2-digit',
          minute: '2-digit',
          hour12: false,
        }).format(date);
    }
  } catch {
    return date.toISOString().slice(11, 16);
  }
}

function drawingsKey(userId: string | null | undefined, symbol: string): string {
  return `perparena.drawings.v1:${userId || 'guest'}:${symbol.toUpperCase()}`;
}

export function loadDrawings(userId: string | null | undefined, symbol: string): ChartDrawing[] {
  if (!symbol) return [];
  try {
    const raw = localStorage.getItem(drawingsKey(userId, symbol));
    if (!raw) return [];
    const parsed = JSON.parse(raw);
    return Array.isArray(parsed) ? (parsed as ChartDrawing[]) : [];
  } catch {
    return [];
  }
}

export function saveDrawings(
  userId: string | null | undefined,
  symbol: string,
  drawings: ChartDrawing[],
): void {
  if (!symbol) return;
  try {
    localStorage.setItem(drawingsKey(userId, symbol), JSON.stringify(drawings));
  } catch {
    // ignore storage quota errors
  }
}

function indicatorsKey(userId: string | null | undefined): string {
  return `perparena.indicators.v2:${userId || 'guest'}`;
}

export function loadIndicators(userId: string | null | undefined): IndicatorInstance[] {
  try {
    const raw = localStorage.getItem(indicatorsKey(userId));
    if (!raw) return createDefaultIndicators();
    const parsed = JSON.parse(raw) as IndicatorInstance[];
    if (!Array.isArray(parsed)) return createDefaultIndicators();
    return parsed.filter((item) => Boolean(item?.instanceId && item?.type));
  } catch {
    return createDefaultIndicators();
  }
}

export function saveIndicators(
  userId: string | null | undefined,
  instances: IndicatorInstance[],
): void {
  try {
    localStorage.setItem(indicatorsKey(userId), JSON.stringify(instances));
  } catch {
    // ignore storage errors
  }
}

export function drawingLabel(drawing: ChartDrawing): string {
  switch (drawing.type) {
    case 'trendline':
      return 'Trend Line';
    case 'hline':
      return `H-Line @ ${drawing.price.toFixed(2)}`;
    case 'range':
      return 'Price Range';
    case 'fib':
      return 'Fib Retracement';
    case 'longBox':
      return 'Long R:R';
    case 'shortBox':
      return 'Short R:R';
  }
}
