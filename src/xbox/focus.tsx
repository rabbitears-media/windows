// Moving between controls with the D-pad: every control is a focusable node of
// the spatial navigation library, which picks the nearest one in the direction
// pressed. DOM focus, which Narrator reads, follows it, so each control's node
// takes tabIndex -1. A text field takes the key events only after A opens it,
// so the D-pad keeps moving between controls until then.
import {
  clearLastFocusedChild,
  FocusContext,
  init,
  pause,
  type NextFocusResolver,
  resume,
  setKeyMap,
  SpatialNavigation,
  useFocusable,
  type UseFocusableConfig,
} from "@noriginmedia/norigin-spatial-navigation";
import { useEffect, useRef, type CSSProperties, type ReactNode } from "react";
import { Icon, type IconName } from "./icon";
import { KEY_MAP } from "./keys";
import { swallowBack } from "./nav";

let started = false;

/** Starts spatial navigation once, with the controller's keys. */
export function startFocus() {
  if (started) return;
  started = true;
  // The app scrolls what it focuses itself.
  init({
    throttle: 80,
    throttleKeypresses: true,
    shouldFocusDOMNode: true,
    domNodeFocusOptions: { preventScroll: true },
  });
  setKeyMap(KEY_MAP);
}

/** A group of controls; it remembers the one last focused, so returning lands there. */
const groups = new Set<string>();

/** Whether key is a FocusGroup's: holding focus on one leaves no control focused. */
export const isGroup = (key: string) => groups.has(key);

/** Makes the group at key, and each group under it, forget the control last focused in it. */
export function forgetFocus(key: string) {
  for (const g of groups)
    if (g === key || SpatialNavigation.isDescendantOf(g, key)) clearLastFocusedChild(g);
}

export function FocusGroup({
  children,
  className,
  style,
  focusKey,
  autoFocus,
  boundary,
  focusable,
  nextFocusResolver,
}: {
  children: ReactNode;
  className?: string;
  style?: CSSProperties;
  focusKey?: string;
  /** Takes focus when it appears. */
  autoFocus?: boolean;
  /** Focus never leaves it by the D-pad. */
  boundary?: boolean;
  /** False keeps the D-pad from entering it from outside; its controls can still be focused by key. */
  focusable?: boolean;
  /** Picks the control the D-pad moves to among its own, measuring none of them. */
  nextFocusResolver?: NextFocusResolver;
}) {
  const {
    ref,
    focusKey: key,
    focusSelf,
  } = useFocusable({
    focusKey,
    focusable,
    trackChildren: true,
    saveLastFocusedChild: true,
    isFocusBoundary: boundary,
    nextFocusResolver,
    measureChildrenLayout: !nextFocusResolver,
  });
  useEffect(() => {
    groups.add(key);
    return () => void groups.delete(key);
  }, [key]);
  useEffect(() => {
    if (autoFocus) focusSelf();
  }, [autoFocus, focusSelf]);
  return (
    <FocusContext.Provider value={key}>
      <div ref={ref} className={className} style={style}>
        {children}
      </div>
    </FocusContext.Provider>
  );
}

type ButtonProps = {
  title?: string;
  icon?: IconName;
  onPress?: () => void;
  onFocus?: () => void;
  primary?: boolean;
  disabled?: boolean;
  autoFocus?: boolean;
  focusKey?: string;
  className?: string;
  label?: string;
  /** A choice's chosen state, spoken as pressed; absent for a button that is no choice. */
  checked?: boolean;
  children?: ReactNode;
};

/** A control the D-pad focuses and A presses; children replace its title. */
export function Button(p: ButtonProps) {
  const { ref: fref, focused } = useFocusRef(p);
  const cls = ["btn", p.primary && "btn-primary", p.disabled && "btn-disabled", p.className];
  return (
    <div
      ref={fref}
      tabIndex={-1}
      role="button"
      aria-label={p.label ?? p.title}
      aria-disabled={p.disabled || undefined}
      aria-pressed={p.checked}
      className={cls.filter(Boolean).join(" ") + (focused ? " focused" : "")}
      onClick={() => !p.disabled && p.onPress?.()}
    >
      {p.children ?? (
        <>
          {p.icon && <Icon name={p.icon} />}
          {p.title && <span>{p.title}</span>}
        </>
      )}
    </div>
  );
}

/** The focus state of a control, scrolled into view as it takes focus. */
export function useFocusRef(p: {
  onPress?: () => void;
  onFocus?: () => void;
  /** Runs before the D-pad moves from the control; false keeps it where it is. */
  onArrowPress?: (direction: string) => boolean;
  disabled?: boolean;
  autoFocus?: boolean;
  focusKey?: string;
}) {
  const config: UseFocusableConfig = {
    focusKey: p.focusKey,
    focusable: !p.disabled,
    onEnterPress: () => p.onPress?.(),
    onArrowPress: p.onArrowPress,
    onFocus: (layout) => {
      (layout.node as HTMLElement | undefined)?.scrollIntoView?.({
        block: "nearest",
        inline: "nearest",
      });
      p.onFocus?.();
    },
  };
  const f = useFocusable<object, HTMLDivElement>(config);
  const { focusSelf } = f;
  // Taken as the control appears only: autoFocus turning true later moves nothing.
  const autoFocus = useRef(p.autoFocus);
  useEffect(() => {
    if (autoFocus.current) focusSelf();
  }, [focusSelf]);
  return f;
}

/** A text field: A opens it for typing, which the console's keyboard does; Enter or B closes it. */
export function Field(p: {
  value: string;
  onChange(value: string): void;
  onSubmit?: () => void;
  placeholder?: string;
  label: string;
  secret?: boolean;
  type?: "email" | "url" | "text";
  focusKey?: string;
}) {
  const input = useRef<HTMLInputElement>(null);
  const { ref: fref, focused } = useFocusRef({
    onPress: () => input.current?.focus(),
    focusKey: p.focusKey,
  });
  // DOM focus goes back to the field, which the D-pad still holds.
  const close = () => fref.current?.focus({ preventScroll: true });
  return (
    <div
      ref={fref}
      tabIndex={-1}
      role="group"
      aria-label={p.label}
      className={"field" + (focused ? " focused" : "")}
    >
      <input
        ref={input}
        aria-label={p.label}
        value={p.value}
        placeholder={p.placeholder}
        type={p.secret ? "password" : (p.type ?? "text")}
        autoCapitalize="none"
        autoCorrect="off"
        spellCheck={false}
        onChange={(e) => p.onChange(e.target.value)}
        onFocus={() => pause()}
        onBlur={() => resume()}
        onKeyDown={(e) => {
          e.stopPropagation();
          if (e.key === "Enter") {
            close();
            p.onSubmit?.();
          } else if (e.key === "Escape" || e.key === "GamepadB") {
            swallowBack();
            close();
          }
        }}
      />
    </div>
  );
}
