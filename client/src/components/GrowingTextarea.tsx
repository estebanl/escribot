import type { ComponentProps } from "react";

/**
 * A writing field that is always as tall as its text, so it never scrolls or
 * needs resizing. `rows` sets the starting height.
 */
export function GrowingTextarea({
  value,
  ...props
}: Omit<ComponentProps<"textarea">, "value" | "className"> & {
  value: string;
}) {
  return (
    <div className="growing-field" data-value={value}>
      <textarea {...props} value={value} className="field" />
    </div>
  );
}
