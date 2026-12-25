import {
  AlignJustify,
  Minus,
  MousePointer2,
  Ruler,
  Trash2,
  TrendingDown,
  TrendingUp,
  Undo2,
} from 'lucide-react';
import type { DrawingTool } from '../lib/drawings';

interface DrawingToolbarProps {
  activeTool: DrawingTool;
  onSelectTool: (tool: DrawingTool) => void;
  drawingsCount: number;
  onUndo: () => void;
  onClearAll: () => void;
}

const TOOLS: { id: DrawingTool; title: string; icon: React.ReactNode }[] = [
  { id: 'cursor', title: 'Cursor / Crosshair (Esc)', icon: <MousePointer2 className="h-4 w-4" /> },
  { id: 'trendline', title: 'Trend Line (2 clicks)', icon: <TrendingUp className="h-4 w-4" /> },
  { id: 'hline', title: 'Horizontal Line (1 click)', icon: <Minus className="h-4 w-4" /> },
  { id: 'range', title: 'Price Range Measure (2 clicks)', icon: <Ruler className="h-4 w-4" /> },
  { id: 'fib', title: 'Fibonacci Retracement (2 clicks)', icon: <AlignJustify className="h-4 w-4" /> },
  { id: 'longBox', title: 'Long Risk/Reward (Entry → Stop)', icon: <TrendingUp className="h-4 w-4 text-emerald-400" /> },
  { id: 'shortBox', title: 'Short Risk/Reward (Entry → Stop)', icon: <TrendingDown className="h-4 w-4 text-rose-400" /> },
];

export function DrawingToolbar({
  activeTool,
  onSelectTool,
  drawingsCount,
  onUndo,
  onClearAll,
}: DrawingToolbarProps) {
  return (
    <div className="flex w-[40px] shrink-0 flex-col items-center gap-1 border-r border-[#242936] bg-[#131722] py-2">
      {TOOLS.map((tool) => {
        const active = activeTool === tool.id;
        return (
          <button
            key={tool.id}
            type="button"
            title={tool.title}
            onClick={() => onSelectTool(tool.id)}
            className={`flex h-7 w-7 cursor-pointer items-center justify-center rounded transition ${
              active
                ? 'bg-[#2962ff] text-white shadow-sm'
                : 'text-[#868993] hover:bg-[#1e222d] hover:text-white'
            }`}
          >
            {tool.icon}
          </button>
        );
      })}

      <div className="my-1.5 h-px w-5 bg-[#242936]" />

      <button
        type="button"
        title="Undo Last Drawing"
        disabled={drawingsCount === 0}
        onClick={onUndo}
        className="flex h-7 w-7 cursor-pointer items-center justify-center rounded text-[#868993] transition hover:bg-[#1e222d] hover:text-white disabled:cursor-not-allowed disabled:opacity-30"
      >
        <Undo2 className="h-3.5 w-3.5" />
      </button>

      <button
        type="button"
        title={`Clear All Drawings (${drawingsCount})`}
        disabled={drawingsCount === 0}
        onClick={onClearAll}
        className="relative flex h-7 w-7 cursor-pointer items-center justify-center rounded text-[#868993] transition hover:bg-rose-500/15 hover:text-rose-300 disabled:cursor-not-allowed disabled:opacity-30"
      >
        <Trash2 className="h-3.5 w-3.5" />
        {drawingsCount > 0 && (
          <span className="absolute -top-0.5 -right-0.5 flex h-3.5 min-w-3.5 items-center justify-center rounded-full bg-[#2962ff] px-1 font-mono text-[8px] font-bold text-white">
            {drawingsCount}
          </span>
        )}
      </button>
    </div>
  );
}
