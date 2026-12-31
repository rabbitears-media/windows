// The menu of choices the library's Sort and the details page's Edition and Audio open: one row
// each, the chosen one checked and focused first; Back closes it.
import type { ReactNode } from "react";
import { Button, FocusGroup } from "./focus";
import { Icon } from "./icon";
import { useCommand } from "./nav";

export function MenuRow(p: {
  title: string;
  checked: boolean;
  autoFocus?: boolean;
  onPress(): void;
}) {
  return (
    <Button label={p.title} checked={p.checked} autoFocus={p.autoFocus} onPress={p.onPress}>
      <span>{p.title}</span>
      {p.checked ? (
        <span className="chosen">
          <Icon name="check" />
        </span>
      ) : null}
    </Button>
  );
}

/** Its children follow the options as further rows. */
export function ChoiceMenu(p: {
  value: string;
  options: { key: string; title: string }[];
  pick(key: string): void;
  close(): void;
  children?: ReactNode;
}) {
  useCommand("back", () => p.close());
  return (
    <FocusGroup className="menu" boundary>
      {p.options.map((o) => (
        <MenuRow
          key={o.key}
          title={o.title}
          checked={o.key === p.value}
          autoFocus={o.key === p.value}
          onPress={() => p.pick(o.key)}
        />
      ))}
      {p.children}
    </FocusGroup>
  );
}
