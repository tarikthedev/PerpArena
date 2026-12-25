import { Layers, Plus, Settings2, Trash2, X } from 'lucide-react';
import { useState } from 'react';
import {
  INDICATOR_PALETTE,
  INDICATOR_TEMPLATES,
  MAX_TOTAL_INDICATORS,
  canAddIndicator,
  formatIndicatorTitle,
  type IndicatorInstance,
  type IndicatorType,
} from '../lib/indicators';

interface IndicatorManagerModalProps {
  open: boolean;
  onClose: () => void;
  instances: IndicatorInstance[];
  onAddIndicator: (type: IndicatorType, overrides?: Partial<IndicatorInstance>) => void;
  onRemoveIndicator: (instanceId: string) => void;
  onEditIndicator: (instance: IndicatorInstance) => void;
}

export function IndicatorManagerModal({
  open,
  onClose,
  instances,
  onAddIndicator,
  onRemoveIndicator,
  onEditIndicator,
}: IndicatorManagerModalProps) {
  const [emaPeriod, setEmaPeriod] = useState('20');
  const [smaPeriod, setSmaPeriod] = useState('50');

  if (!open) return null;

  const overlays = INDICATOR_TEMPLATES.filter((t) => t.category === 'overlay');
  const oscillators = INDICATOR_TEMPLATES.filter((t) => t.category === 'oscillator');

  const handleAdd = (type: IndicatorType) => {
    if (!canAddIndicator(instances, type).allowed) return;
    if (type === 'ema') {
      const p = Math.max(2, Math.min(500, Math.floor(Number(emaPeriod) || 20)));
      onAddIndicator('ema', { period: p });
      return;
    }
    if (type === 'sma') {
      const p = Math.max(2, Math.min(500, Math.floor(Number(smaPeriod) || 50)));
      onAddIndicator('sma', { period: p });
      return;
    }
    onAddIndicator(type);
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/65 p-4 backdrop-blur-xs"
      onClick={onClose}
    >
      <div
        className="w-full max-w-lg rounded-xl border border-[#2e3446] bg-[#131722] shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center justify-between border-b border-[#242936] px-4 py-3">
          <div className="flex items-center gap-2">
            <Layers className="h-4 w-4 text-[#6694ff]" />
            <h3 className="text-sm font-semibold text-white">Indicators &amp; Strategies</h3>
            <span
              className={`rounded px-1.5 py-0.5 font-mono text-[10px] font-semibold ${
                instances.length >= MAX_TOTAL_INDICATORS
                  ? 'bg-amber-500/20 text-amber-300'
                  : 'bg-[#1e222d] text-[#a5aab5]'
              }`}
            >
              {instances.length} / {MAX_TOTAL_INDICATORS}
            </span>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="cursor-pointer rounded p-1 text-[#868993] hover:bg-[#1e222d] hover:text-white"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="max-h-[72vh] space-y-4 overflow-y-auto p-4">
          {instances.length > 0 && (
            <div>
              <p className="mb-1.5 text-[10px] font-semibold tracking-wider text-[#868993] uppercase">
                Active on Chart ({instances.length} / {MAX_TOTAL_INDICATORS})
              </p>
              <div className="flex flex-wrap gap-1.5">
                {instances.map((inst) => (
                  <div
                    key={inst.instanceId}
                    className="inline-flex items-center gap-1.5 rounded-md border border-[#2e3446] bg-[#0b0e14] px-2 py-1 font-mono text-[11px] text-[#d1d4dc]"
                  >
                    <span
                      className="h-2 w-2 rounded-full"
                      style={{ backgroundColor: inst.color }}
                    />
                    <span>{formatIndicatorTitle(inst)}</span>
                    {inst.type !== 'volume' && (
                      <button
                        type="button"
                        onClick={() => onEditIndicator(inst)}
                        className="cursor-pointer text-[#868993] hover:text-white"
                        title="Configure indicator"
                      >
                        <Settings2 className="h-3 w-3" />
                      </button>
                    )}
                    <button
                      type="button"
                      onClick={() => onRemoveIndicator(inst.instanceId)}
                      className="cursor-pointer text-[#868993] hover:text-rose-300"
                      title="Remove indicator"
                    >
                      <Trash2 className="h-3 w-3" />
                    </button>
                  </div>
                ))}
              </div>
            </div>
          )}

          <div>
            <p className="mb-2 text-[10px] font-semibold tracking-wider text-[#868993] uppercase">
              Chart Overlays
            </p>
            <div className="space-y-1.5">
              {overlays.map((tpl) => {
                const check = canAddIndicator(instances, tpl.type);
                return (
                  <div
                    key={tpl.type}
                    className="flex items-center justify-between gap-3 rounded-lg border border-[#242936] bg-[#0b0e14] px-3 py-2"
                  >
                    <div className="min-w-0 flex-1">
                      <div className="flex items-center gap-2">
                        <span
                          className="h-2 w-2 shrink-0 rounded-full"
                          style={{ backgroundColor: tpl.defaultColor }}
                        />
                        <span className="text-xs font-semibold text-white">{tpl.label}</span>
                      </div>
                      <p className="mt-0.5 text-[10px] text-[#868993]">{tpl.description}</p>
                    </div>

                    <div className="flex shrink-0 items-center gap-1.5">
                      {tpl.type === 'ema' && (
                        <input
                          type="number"
                          min={2}
                          max={500}
                          value={emaPeriod}
                          onChange={(e) => setEmaPeriod(e.target.value)}
                          placeholder="Length"
                          title="EMA length (e.g. 9, 21, 50)"
                          className="w-16 rounded border border-[#2e3446] bg-[#131722] px-2 py-1 text-center font-mono text-xs text-white outline-none focus:border-[#2962ff]"
                        />
                      )}
                      {tpl.type === 'sma' && (
                        <input
                          type="number"
                          min={2}
                          max={500}
                          value={smaPeriod}
                          onChange={(e) => setSmaPeriod(e.target.value)}
                          placeholder="Length"
                          title="SMA length (e.g. 20, 50, 200)"
                          className="w-16 rounded border border-[#2e3446] bg-[#131722] px-2 py-1 text-center font-mono text-xs text-white outline-none focus:border-[#2962ff]"
                        />
                      )}
                      <button
                        type="button"
                        disabled={!check.allowed}
                        onClick={() => handleAdd(tpl.type)}
                        className="inline-flex cursor-pointer items-center gap-1 rounded-md bg-[#2962ff] px-2.5 py-1 text-[11px] font-semibold text-white transition hover:bg-[#1e53e5] disabled:cursor-not-allowed disabled:bg-[#1e222d] disabled:text-[#686d78]"
                      >
                        {check.allowed ? (
                          <>
                            <Plus className="h-3 w-3" />
                            Add
                          </>
                        ) : (
                          check.reason
                        )}
                      </button>
                    </div>
                  </div>
                );
              })}
            </div>
          </div>

          <div>
            <p className="mb-2 text-[10px] font-semibold tracking-wider text-[#868993] uppercase">
              Sub-Pane Oscillators (max 2)
            </p>
            <div className="space-y-1.5">
              {oscillators.map((tpl) => {
                const check = canAddIndicator(instances, tpl.type);
                return (
                  <div
                    key={tpl.type}
                    className="flex items-center justify-between gap-3 rounded-lg border border-[#242936] bg-[#0b0e14] px-3 py-2"
                  >
                    <div className="min-w-0 flex-1">
                      <div className="flex items-center gap-2">
                        <span
                          className="h-2 w-2 shrink-0 rounded-full"
                          style={{ backgroundColor: tpl.defaultColor }}
                        />
                        <span className="text-xs font-semibold text-white">{tpl.label}</span>
                      </div>
                      <p className="mt-0.5 text-[10px] text-[#868993]">{tpl.description}</p>
                    </div>
                    <button
                      type="button"
                      disabled={!check.allowed}
                      onClick={() => handleAdd(tpl.type)}
                      className="inline-flex shrink-0 cursor-pointer items-center gap-1 rounded-md bg-[#2962ff] px-2.5 py-1 text-[11px] font-semibold text-white transition hover:bg-[#1e53e5] disabled:cursor-not-allowed disabled:bg-[#1e222d] disabled:text-[#686d78]"
                    >
                      {check.allowed ? (
                        <>
                          <Plus className="h-3 w-3" />
                          Add
                        </>
                      ) : (
                        check.reason
                      )}
                    </button>
                  </div>
                );
              })}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

interface IndicatorSettingsModalProps {
  instance: IndicatorInstance | null;
  onClose: () => void;
  onUpdate: (instanceId: string, patch: Partial<IndicatorInstance>) => void;
}

export function IndicatorSettingsModal({
  instance,
  onClose,
  onUpdate,
}: IndicatorSettingsModalProps) {
  if (!instance) return null;

  const setNum = (key: keyof IndicatorInstance, raw: string, min: number, max: number) => {
    const val = Number(raw);
    if (!Number.isFinite(val)) return;
    onUpdate(instance.instanceId, { [key]: Math.max(min, Math.min(max, val)) });
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/65 p-4 backdrop-blur-xs"
      onClick={onClose}
    >
      <div
        className="w-full max-w-xs rounded-xl border border-[#2e3446] bg-[#131722] shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center justify-between border-b border-[#242936] px-4 py-3">
          <div className="flex items-center gap-2">
            <Settings2 className="h-4 w-4 text-[#6694ff]" />
            <h3 className="text-sm font-semibold text-white">
              {formatIndicatorTitle(instance)} Settings
            </h3>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="cursor-pointer rounded p-1 text-[#868993] hover:bg-[#1e222d] hover:text-white"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <div className="space-y-3.5 p-4">
          {(instance.type === 'ema' || instance.type === 'sma') && (
            <Field label="Length (Period)">
              <input
                type="number"
                min={2}
                max={500}
                value={instance.period ?? 20}
                onChange={(e) => setNum('period', e.target.value, 2, 500)}
                className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
              />
            </Field>
          )}

          {instance.type === 'bb' && (
            <>
              <Field label="Length (Period)">
                <input
                  type="number"
                  min={2}
                  max={200}
                  value={instance.period ?? 20}
                  onChange={(e) => setNum('period', e.target.value, 2, 200)}
                  className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
                />
              </Field>
              <Field label="StdDev Multiplier">
                <input
                  type="number"
                  step={0.1}
                  min={0.5}
                  max={5}
                  value={instance.stdDev ?? 2}
                  onChange={(e) => setNum('stdDev', e.target.value, 0.5, 5)}
                  className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
                />
              </Field>
            </>
          )}

          {instance.type === 'rsi' && (
            <>
              <Field label="RSI Length">
                <input
                  type="number"
                  min={2}
                  max={100}
                  value={instance.period ?? 14}
                  onChange={(e) => setNum('period', e.target.value, 2, 100)}
                  className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-3 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
                />
              </Field>
              <div className="grid grid-cols-2 gap-2">
                <Field label="Overbought">
                  <input
                    type="number"
                    min={50}
                    max={95}
                    value={instance.overbought ?? 70}
                    onChange={(e) => setNum('overbought', e.target.value, 50, 95)}
                    className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-2.5 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
                  />
                </Field>
                <Field label="Oversold">
                  <input
                    type="number"
                    min={5}
                    max={50}
                    value={instance.oversold ?? 30}
                    onChange={(e) => setNum('oversold', e.target.value, 5, 50)}
                    className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-2.5 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
                  />
                </Field>
              </div>
            </>
          )}

          {instance.type === 'macd' && (
            <div className="grid grid-cols-3 gap-2">
              <Field label="Fast">
                <input
                  type="number"
                  min={2}
                  max={100}
                  value={instance.fastPeriod ?? 12}
                  onChange={(e) => setNum('fastPeriod', e.target.value, 2, 100)}
                  className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-2 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
                />
              </Field>
              <Field label="Slow">
                <input
                  type="number"
                  min={3}
                  max={200}
                  value={instance.slowPeriod ?? 26}
                  onChange={(e) => setNum('slowPeriod', e.target.value, 3, 200)}
                  className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-2 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
                />
              </Field>
              <Field label="Signal">
                <input
                  type="number"
                  min={2}
                  max={100}
                  value={instance.signalPeriod ?? 9}
                  onChange={(e) => setNum('signalPeriod', e.target.value, 2, 100)}
                  className="w-full rounded-md border border-[#2e3446] bg-[#0b0e14] px-2 py-1.5 font-mono text-sm text-white outline-none focus:border-[#2962ff]"
                />
              </Field>
            </div>
          )}

          <Field label="Line Color">
            <div className="flex flex-wrap gap-1.5">
              {INDICATOR_PALETTE.map((hex) => (
                <button
                  key={hex}
                  type="button"
                  onClick={() => onUpdate(instance.instanceId, { color: hex })}
                  className={`h-6 w-6 cursor-pointer rounded-full border-2 transition ${
                    instance.color === hex ? 'scale-110 border-white' : 'border-transparent'
                  }`}
                  style={{ backgroundColor: hex }}
                />
              ))}
            </div>
          </Field>

          <button
            type="button"
            onClick={onClose}
            className="w-full cursor-pointer rounded-md bg-[#2962ff] py-2 text-xs font-semibold text-white hover:bg-[#1e53e5]"
          >
            Done
          </button>
        </div>
      </div>
    </div>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div>
      <label className="mb-1 block text-[11px] font-medium text-[#a5aab5]">{label}</label>
      {children}
    </div>
  );
}
