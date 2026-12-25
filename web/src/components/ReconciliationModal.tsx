import { CheckCircle2, RefreshCw, ShieldAlert, ShieldCheck, X } from 'lucide-react';
import { useState } from 'react';
import { useTrading } from '../context/TradingContext';
import { formatCurrency } from '../lib/format';

export function ReconciliationModal() {
  const {
    reconciliationModalOpen,
    setReconciliationModalOpen,
    reconciliation,
    fetchReconciliation,
  } = useTrading();
  const [loading, setLoading] = useState(false);

  if (!reconciliationModalOpen) return null;

  const handleRefresh = async () => {
    setLoading(true);
    try {
      await fetchReconciliation();
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs">
      <div className="w-full max-w-lg rounded-xl border border-[#2e3446] bg-[#131722] shadow-2xl">
        <div className="flex items-center justify-between border-b border-[#242936] px-5 py-4">
          <div className="flex items-center gap-2.5">
            {reconciliation?.isFullyReconciled ? (
              <ShieldCheck className="h-5 w-5 text-emerald-400" />
            ) : (
              <ShieldAlert className="h-5 w-5 text-amber-400" />
            )}
            <div>
              <h2 className="text-sm font-semibold text-white">Cross-Margin Reconciliation Audit</h2>
              <p className="text-[11px] text-[#868993]">
                Real-time verification of all 5 Futures ledger &amp; margin invariants
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={() => setReconciliationModalOpen(false)}
            className="cursor-pointer rounded-md p-1 text-[#868993] hover:bg-[#1e222d] hover:text-white"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="space-y-4 p-5">
          {!reconciliation ? (
            <div className="py-8 text-center text-xs text-[#868993]">Running audit checks…</div>
          ) : (
            <>
              <div
                className={`flex items-center gap-2 rounded-lg border px-3.5 py-2.5 text-xs font-medium ${
                  reconciliation.isFullyReconciled
                    ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-300'
                    : 'border-rose-500/30 bg-rose-500/10 text-rose-300'
                }`}
              >
                <CheckCircle2 className="h-4 w-4 shrink-0" />
                {reconciliation.isFullyReconciled
                  ? 'All 5 cross-margin invariants are strictly balanced.'
                  : 'Mismatch detected. Review the details below.'}
              </div>

              <div className="space-y-2 rounded-lg border border-[#242936] bg-[#0b0e14] p-3.5 text-xs">
                <CheckRow label="3-Bucket Ledger Matches Account" ok={reconciliation.ledgerMatchesAccount} />
                <CheckRow label="Active Order Margins Match Reserved" ok={reconciliation.orderReservesMatchAccount} />
                <CheckRow label="Open Position Margins Match Account" ok={reconciliation.positionMarginMatchesAccount} />
              </div>

              <div className="grid grid-cols-2 gap-2.5 font-mono text-xs tabular-nums">
                <MetricCard label="Account Available" value={formatCurrency(reconciliation.accountAvailable)} />
                <MetricCard label="Ledger Available Sum" value={formatCurrency(reconciliation.ledgerAvailableSum)} />
                <MetricCard label="Account Order Reserve" value={formatCurrency(reconciliation.accountReserved)} />
                <MetricCard label="Active Orders Sum" value={formatCurrency(reconciliation.activeOrdersReservedSum)} />
                <MetricCard label="Account Pos. Margin" value={formatCurrency(reconciliation.accountPositionMargin)} />
                <MetricCard label="Open Pos. Margin Sum" value={formatCurrency(reconciliation.openPositionsInitialMarginSum)} />
              </div>
            </>
          )}

          <div className="flex justify-end gap-2 pt-1">
            <button
              type="button"
              disabled={loading}
              onClick={() => void handleRefresh()}
              className="inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#1e222d] px-3 py-1.5 text-xs font-medium text-[#d1d4dc] hover:text-white disabled:opacity-50"
            >
              <RefreshCw className={`h-3.5 w-3.5 ${loading ? 'animate-spin' : ''}`} />
              Re-Run Audit
            </button>
            <button
              type="button"
              onClick={() => setReconciliationModalOpen(false)}
              className="cursor-pointer rounded-md bg-[#2962ff] px-3 py-1.5 text-xs font-semibold text-white hover:bg-[#1e53e5]"
            >
              Close
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}

function CheckRow({ label, ok }: { label: string; ok: boolean }) {
  return (
    <div className="flex items-center justify-between gap-2">
      <span className="text-[#d1d4dc]">{label}</span>
      <span
        className={`rounded px-2 py-0.5 font-mono text-[10px] font-semibold uppercase ${
          ok ? 'bg-emerald-500/15 text-emerald-300' : 'bg-rose-500/15 text-rose-300'
        }`}
      >
        {ok ? 'Pass' : 'Fail'}
      </span>
    </div>
  );
}

function MetricCard({ label, value }: { label: string; value: string }) {
  return (
    <div className="rounded-md border border-[#242936] bg-[#0b0e14] px-3 py-2">
      <div className="font-sans text-[10px] text-[#868993] uppercase">{label}</div>
      <div className="mt-0.5 text-sm font-semibold text-white">{value}</div>
    </div>
  );
}
