import type { CandleInterval } from '../types/api';

export function decimalsFromStep(step: number | undefined): number {
  if (!step || step <= 0 || !Number.isFinite(step)) {
    return 2;
  }

  const normalized = step.toFixed(8).replace(/0+$/, '');
  const dotIndex = normalized.indexOf('.');
  if (dotIndex === -1) {
    return 0;
  }

  return Math.min(8, normalized.length - dotIndex - 1);
}

export function formatPrice(value: number | null | undefined, tickSize?: number): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }

  const decimals = Math.max(2, decimalsFromStep(tickSize));
  return value.toLocaleString('en-US', {
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
  });
}

export function formatQuantity(value: number | null | undefined, lotSize?: number): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }

  const maxDecimals = lotSize ? Math.max(0, decimalsFromStep(lotSize)) : 6;
  return value.toLocaleString('en-US', {
    minimumFractionDigits: 0,
    maximumFractionDigits: Math.min(8, Math.max(maxDecimals, 4)),
  });
}

export function formatCompactVolume(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }

  if (value >= 1_000_000) {
    return `${(value / 1_000_000).toFixed(2)}M`;
  }
  if (value >= 1_000) {
    return `${(value / 1_000).toFixed(2)}K`;
  }

  return value.toLocaleString('en-US', { maximumFractionDigits: 4 });
}

export function formatCurrency(
  value: number | null | undefined,
  options?: { signed?: boolean; currency?: string; decimals?: number },
): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }

  const decimals = options?.decimals ?? 2;
  const abs = Math.abs(value).toLocaleString('en-US', {
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
  });

  const sign = value < 0 ? '-' : options?.signed && value > 0 ? '+' : '';
  const symbol = (options?.currency ?? 'USD') === 'USD' ? '$' : `${options?.currency} `;
  return `${sign}${symbol}${abs}`;
}

export function formatSignedNumber(value: number | null | undefined, decimals = 2): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }

  const formatted = Math.abs(value).toLocaleString('en-US', {
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
  });

  if (value > 0) return `+${formatted}`;
  if (value < 0) return `-${formatted}`;
  return formatted;
}

export function formatPercent(value: number | null | undefined, signed = true): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }

  const formatted = Math.abs(value).toFixed(2);
  if (!signed) {
    return `${value < 0 ? '-' : ''}${formatted}%`;
  }
  if (value > 0) return `+${formatted}%`;
  if (value < 0) return `-${formatted}%`;
  return `0.00%`;
}

export function formatTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return '—';
  }

  return date.toLocaleTimeString('en-US', {
    hour12: false,
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  });
}

export function formatDateTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return '—';
  }

  return date.toLocaleString('en-US', {
    month: 'short',
    day: '2-digit',
    hour12: false,
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  });
}

export function quantizeToStep(value: number, step: number, mode: 'floor' | 'round'): number {
  if (!Number.isFinite(value) || value <= 0) {
    return 0;
  }
  if (!Number.isFinite(step) || step <= 0) {
    return value;
  }

  const decimals = decimalsFromStep(step);
  const scale = 10 ** decimals;
  const scaledValue = Math.round(value * scale * 1000) / 1000;
  const scaledStep = Math.round(step * scale);

  if (scaledStep <= 0) {
    return value;
  }

  const units =
    mode === 'floor'
      ? Math.floor(scaledValue / scaledStep)
      : Math.round(scaledValue / scaledStep);

  return Number(((units * scaledStep) / scale).toFixed(decimals));
}

export function intervalToSeconds(interval: CandleInterval): number {
  switch (interval) {
    case '1m':
      return 60;
    case '5m':
      return 300;
    case '15m':
      return 900;
    case '1h':
      return 3600;
    case '4h':
      return 14400;
    case '1d':
      return 86400;
  }
}

export function quoteMidPrice(bid: number, ask: number): number {
  return (bid + ask) / 2;
}

export function spreadBps(bid: number, ask: number): number {
  const mid = quoteMidPrice(bid, ask);
  if (mid <= 0) return 0;
  return ((ask - bid) / mid) * 10_000;
}
