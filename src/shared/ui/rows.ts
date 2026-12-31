import { useLayoutEffect, useRef, useState } from "react";
import { useShown } from "./shown";

// Rows drawn past each edge of the window, so a scroll or Tab finds cards already drawn.
const OVERSCAN = 3;
// Cards drawn before the grid has been measured.
const FIRST = 60;

interface Span {
  count: number;
  from: number;
  to: number;
  before: number;
  after: number;
}

const unmeasured = (count: number): Span => ({ count, from: 0, to: FIRST, before: 0, after: 0 });

/**
 * Which of a grid's count cards to draw: those of the rows near the window,
 * with the rows above and below left as padding of their height. Every card
 * must be as tall as the first. Hidden, the grid keeps the cards it last drew.
 * Reveal draws a card past the window, until the scroll to it reaches it.
 */
export function useRows(count: number) {
  const ref = useRef<HTMLDivElement>(null);
  const shown = useShown();
  const [measured, setSpan] = useState(() => unmeasured(count));
  const [pin, setPin] = useState<{ count: number; index: number }>();
  useLayoutEffect(() => {
    const grid = ref.current;
    if (!grid || !shown) return;
    const measure = () => {
      const card = grid.firstElementChild as HTMLElement | null;
      if (!card?.offsetHeight) return;
      const style = getComputedStyle(grid);
      const columns = style.gridTemplateColumns.split(" ").length;
      const stride = card.offsetHeight + parseFloat(style.rowGap);
      const rows = Math.ceil(count / columns);
      const top = -grid.getBoundingClientRect().top;
      let first = Math.min(rows, Math.max(0, Math.floor(top / stride) - OVERSCAN));
      let last = Math.min(
        rows,
        Math.max(first, Math.ceil((top + innerHeight) / stride) + OVERSCAN),
      );
      if (pin?.count === count) {
        const at = Math.floor(pin.index / columns);
        if (at < first || at >= last) {
          first = Math.min(first, at);
          last = Math.max(last, at + 1);
        } else setPin(undefined);
      }
      const next = {
        count,
        from: first * columns,
        to: last * columns,
        before: first * stride,
        after: (rows - last) * stride,
      };
      setSpan((s) => (JSON.stringify(s) === JSON.stringify(next) ? s : next));
    };
    measure();
    document.addEventListener("scroll", measure, { capture: true, passive: true });
    addEventListener("resize", measure);
    return () => {
      document.removeEventListener("scroll", measure, { capture: true });
      removeEventListener("resize", measure);
    };
  }, [count, shown, pin]);
  // A span measured for another count may hold no card to measure by.
  return {
    ref,
    span: measured.count === count ? measured : unmeasured(count),
    reveal: (index: number) => setPin({ count, index }),
  };
}
