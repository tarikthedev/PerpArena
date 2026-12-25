export interface BrandLogoProps {
  size?: 'sm' | 'md';
  showBadge?: boolean;
}

export function BrandLogo({ size = 'md', showBadge = true }: BrandLogoProps) {
  const imgSize = size === 'sm' ? 'h-7 w-7' : 'h-8 w-8';
  const titleSize = size === 'sm' ? 'text-[13px]' : 'text-sm';

  return (
    <div className="flex items-center gap-2.5">
      <img
        src="/logo.jpg"
        alt="PerpArena"
        className={`${imgSize} shrink-0 rounded-lg object-cover ring-1 ring-sky-400/25 shadow-sm shadow-sky-500/20`}
      />
      <div className="leading-tight">
        <div className="flex items-center gap-1.5">
          <span className={`${titleSize} font-bold tracking-tight text-white`}>PerpArena</span>
          {showBadge && (
            <span className="rounded bg-amber-500/15 px-1.5 py-0.5 text-[9px] font-semibold tracking-wider text-amber-300 uppercase">
              Perp
            </span>
          )}
        </div>
        <span className="block text-[10px] font-medium tracking-wide text-[#868993]">
          Your Market. Your Competition.
        </span>
      </div>
    </div>
  );
}
