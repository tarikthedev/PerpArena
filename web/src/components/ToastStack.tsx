import { AlertCircle, CheckCircle2, Info, X } from 'lucide-react';
import { useTrading } from '../context/TradingContext';

export function ToastStack() {
  const { toasts, dismissToast } = useTrading();

  if (toasts.length === 0) {
    return null;
  }

  return (
    <div className="pointer-events-none fixed right-4 bottom-4 z-50 flex w-full max-w-xs flex-col gap-2">
      {toasts.map((toast) => {
        const toneStyles =
          toast.tone === 'success'
            ? 'border-emerald-500/40 bg-[#131d1a] text-emerald-200'
            : toast.tone === 'error'
              ? 'border-rose-500/40 bg-[#1f1316] text-rose-200'
              : toast.tone === 'warning'
                ? 'border-amber-500/40 bg-[#1f1a12] text-amber-200'
                : 'border-[#2962ff]/40 bg-[#131826] text-[#d1d4dc]';

        const icon =
          toast.tone === 'success' ? (
            <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-emerald-400" />
          ) : toast.tone === 'error' ? (
            <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-rose-400" />
          ) : (
            <Info className="mt-0.5 h-4 w-4 shrink-0 text-[#6694ff]" />
          );

        return (
          <div
            key={toast.id}
            className={`pointer-events-auto flex items-start gap-2.5 rounded-lg border px-3 py-2.5 shadow-xl ${toneStyles}`}
          >
            {icon}
            <div className="min-w-0 flex-1">
              <p className="text-xs font-semibold text-white">{toast.title}</p>
              {toast.description && (
                <p className="mt-0.5 text-[11px] leading-snug opacity-90">{toast.description}</p>
              )}
            </div>
            <button
              type="button"
              onClick={() => dismissToast(toast.id)}
              className="cursor-pointer rounded p-0.5 opacity-60 hover:opacity-100"
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>
        );
      })}
    </div>
  );
}
