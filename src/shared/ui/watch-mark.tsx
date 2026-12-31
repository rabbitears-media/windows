import { stepLabel, type WatchStep } from "@rabbit-ears/core/watched";

/**
 * The watched mark: a full dot unwatched, a ring with a filled wedge of what
 * is left partly, the ring alone watched, as the core package's watchIcon names.
 */
export function WatchMark({
  step,
  size,
  stroke,
}: {
  step: WatchStep;
  size: number;
  stroke: number;
}) {
  const r = 10;
  const left = (100 - step) / 100;
  const end = 2 * Math.PI * left;
  const x = 12 + r * Math.sin(end);
  const y = 12 - r * Math.cos(end);
  const wedge =
    step <= 0 || step >= 100
      ? undefined
      : `M12 12 L12 ${12 - r} A${r} ${r} 0 ${left > 0.5 ? 1 : 0} 1 ${x.toFixed(2)} ${y.toFixed(2)} Z`;
  return (
    <svg
      className="watch-mark"
      width={size}
      height={size}
      viewBox="0 0 24 24"
      aria-label={stepLabel(step)}
    >
      <circle
        cx="12"
        cy="12"
        r={r}
        fill={step <= 0 ? "currentColor" : "none"}
        stroke="currentColor"
        strokeWidth={stroke}
      />
      {wedge && <path d={wedge} fill="currentColor" />}
    </svg>
  );
}
