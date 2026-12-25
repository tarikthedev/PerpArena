import { Search } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTrading } from '../context/TradingContext';
import { formatPrice, quoteMidPrice } from '../lib/format';
import type { PositionSide } from '../types/api';

type WatchlistFilter = 'All' | 'Open';

function formatUsdVolume(vol: number | null | undefined): string {
  if (vol === null || vol === undefined || !Number.isFinite(vol) || vol <= 0) {
    return '—';
  }
  if (vol >= 1_000_000_000) return `$${(vol / 1_000_000_000).toFixed(2)}B`;
  if (vol >= 1_000_000) return `$${(vol / 1_000_000).toFixed(1)}M`;
  if (vol >= 1_000) return `$${(vol / 1_000).toFixed(0)}K`;
  return `$${vol.toFixed(0)}`;
}

export function WatchlistSidebar() {
  const {
    instruments,
    instrumentsLoading,
    instrumentsError,
    selectedSymbol,
    setSelectedSymbol,
    quotesBySymbol,
    portfolio,
  } = useTrading();

  const [query, setQuery] = useState('');
  const [filter, setFilter] = useState<WatchlistFilter>('All');

  const positionBySymbol = useMemo(() => {
    const map: Record<string, { side: PositionSide; leverage: number }> = {};
    for (const pos of portfolio?.openPositions ?? []) {
      if (pos.netQuantity !== 0) {
        map[pos.symbol] = { side: pos.side, leverage: pos.leverage };
      }
    }
    return map;
  }, [portfolio?.openPositions]);

  // Sort strictly by live 24h quote volume DESC (highest volume like BTCUSDT on top!)
  const filteredInstruments = useMemo(() => {
    const needle = query.trim().toLowerCase();
    const filtered = instruments.filter((inst) => {
      if (filter === 'Open' && !positionBySymbol[inst.symbol]) return false;
      if (!needle) return true;
      return (
        inst.symbol.toLowerCase().includes(needle) ||
        inst.name.toLowerCase().includes(needle)
      );
    });

    return filtered
      .map((inst, index) => ({
        inst,
        index,
        volume: quotesBySymbol[inst.symbol]?.quote.quoteVolume24h ?? inst.latestQuote?.quoteVolume24h ?? -1,
      }))
      .sort((a, b) => {
        if (a.volume !== b.volume) return b.volume - a.volume;
        return a.index - b.index;
      })
      .map((entry) => entry.inst);
  }, [instruments, query, filter, positionBySymbol, quotesBySymbol]);

  return (
    <aside className="flex h-full flex-col border-r border-[#242936] bg-[#131722]">
      <div className="border-b border-[#242936] p-3">
        <div className="mb-2.5 flex items-center justify-between">
          <h2 className="text-xs font-semibold tracking-wider text-[#d1d4dc] uppercase">
            Perpetuals
          </h2>
          <span className="font-mono text-[10px] text-[#868993]">
            {instruments.length} · by Vol
          </span>
        </div>

        <div className="relative mb-2">
          <Search className="pointer-events-none absolute top-1/2 left-2.5 h-3.5 w-3.5 -translate-y-1/2 text-[#868993]" />
          <input
            type="text"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search contract..."
            className="w-full rounded-md border border-[#242936] bg-[#0b0e14] py-1.5 pr-2.5 pl-8 text-xs text-white placeholder-[#686d78] transition outline-none focus:border-[#2962ff]"
          />
        </div>

        <div className="grid grid-cols-2 gap-1 rounded-md bg-[#0b0e14] p-0.5">
          {(
            [
              { id: 'All', label: 'All Markets' },
              { id: 'Open', label: 'Open Positions' },
            ] as const
          ).map((tab) => (
            <button
              key={tab.id}
              type="button"
              onClick={() => setFilter(tab.id)}
              className={`cursor-pointer rounded py-1 text-[11px] font-medium transition ${
                filter === tab.id ? 'bg-[#1e222d] text-white' : 'text-[#868993] hover:text-[#d1d4dc]'
              }`}
            >
              {tab.label}
            </button>
          ))}
        </div>
      </div>

      <div className="flex-1 overflow-y-auto">
        {instrumentsLoading && (
          <div className="space-y-2 p-3">
            {[1, 2, 3, 4, 5, 6].map((n) => (
              <div key={n} className="h-12 animate-pulse rounded-md bg-[#1e222d]/60" />
            ))}
          </div>
        )}

        {instrumentsError && (
          <div className="m-3 rounded-md border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-300">
            {instrumentsError}
          </div>
        )}

        {!instrumentsLoading && !instrumentsError && filteredInstruments.length === 0 && (
          <div className="p-4 text-center text-xs text-[#868993]">No matching contracts.</div>
        )}

        {filteredInstruments.map((inst) => {
          const meta = quotesBySymbol[inst.symbol];
          const quote = meta?.quote ?? inst.latestQuote;
          const displayPrice = quote
            ? quote.markPrice || quoteMidPrice(quote.bidPrice, quote.askPrice)
            : null;
          const vol24h = quote?.quoteVolume24h ?? null;
          const chg24h = quote?.priceChangePercent24h ?? null;
          const isSelected = inst.symbol === selectedSymbol;
          const openPos = positionBySymbol[inst.symbol];
          const flashClass =
            meta?.direction === 'up'
              ? 'flash-up'
              : meta?.direction === 'down'
                ? 'flash-down'
                : '';

          return (
            <button
              key={inst.id}
              type="button"
              onClick={() => setSelectedSymbol(inst.symbol)}
              className={`group relative flex w-full cursor-pointer flex-col gap-0.5 border-b border-[#1c202c] px-3 py-2 text-left transition ${
                isSelected ? 'bg-[#1e222d]' : 'hover:bg-[#1a1f2b]'
              }`}
            >
              {isSelected && (
                <span className="absolute top-0 bottom-0 left-0 w-0.5 bg-[#2962ff]" />
              )}

              <div className="flex items-center justify-between gap-2">
                <div className="flex min-w-0 items-center gap-1.5">
                  <span className="font-mono text-xs font-semibold text-white">{inst.symbol}</span>
                  {openPos ? (
                    <span
                      className={`shrink-0 rounded px-1 py-0.25 font-mono text-[8px] font-semibold ${
                        openPos.side === 'Long'
                          ? 'bg-emerald-500/20 text-emerald-300'
                          : 'bg-rose-500/20 text-rose-300'
                      }`}
                    >
                      {openPos.side === 'Long' ? 'L' : 'S'} {openPos.leverage}x
                    </span>
                  ) : (
                    <span className="rounded bg-amber-500/10 px-1 py-0.25 text-[8px] font-semibold tracking-wide text-amber-300 uppercase">
                      Perp
                    </span>
                  )}
                </div>

                <span
                  key={meta?.tickSeq ?? 0}
                  className={`rounded px-1 font-mono text-xs font-semibold tabular-nums ${flashClass} ${
                    meta?.direction === 'up'
                      ? 'text-[#089981]'
                      : meta?.direction === 'down'
                        ? 'text-[#f23645]'
                        : 'text-[#d1d4dc]'
                  }`}
                >
                  {formatPrice(displayPrice, inst.tickSize)}
                </span>
              </div>

              <div className="flex items-center justify-between gap-2 font-mono text-[10px] tabular-nums">
                <span className="text-[#686d78]">
                  Vol <span className="text-[#868993]">{formatUsdVolume(vol24h)}</span>
                </span>

                {chg24h !== null && chg24h !== undefined ? (
                  <span
                    className={`font-medium ${
                      chg24h > 0
                        ? 'text-[#089981]'
                        : chg24h < 0
                          ? 'text-[#f23645]'
                          : 'text-[#868993]'
                    }`}
                  >
                    {chg24h > 0 ? '+' : ''}
                    {chg24h.toFixed(2)}%
                  </span>
                ) : (
                  <span className="text-[#686d78]">—</span>
                )}
              </div>
            </button>
          );
        })}
      </div>
    </aside>
  );
}
