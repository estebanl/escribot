import type { HTMLAttributes } from "react";
import { cn } from "./cn";

export type CardPadding = "none" | "sm" | "md" | "lg";
export type CardRadius = "xl" | "2xl";
export type CardElement = "div" | "section" | "article";

const PADDING: Record<CardPadding, string> = {
  none: "",
  sm: "p-4",
  md: "p-5",
  lg: "p-6",
};

const RADIUS: Record<CardRadius, string> = {
  xl: "rounded-xl",
  "2xl": "rounded-2xl",
};

export interface CardProps extends HTMLAttributes<HTMLElement> {
  as?: CardElement;
  padding?: CardPadding;
  radius?: CardRadius;
  interactive?: boolean;
}

export function cardClasses({
  padding = "md",
  radius = "2xl",
  interactive = false,
  className,
}: Pick<CardProps, "padding" | "radius" | "interactive" | "className"> = {}): string {
  return cn(
    "bg-surface border border-line shadow-card",
    RADIUS[radius],
    PADDING[padding],
    interactive && "transition hover:border-line-strong",
    className,
  );
}

export function Card({
  as: Component = "div",
  padding = "md",
  radius = "2xl",
  interactive = false,
  className,
  ...rest
}: CardProps) {
  return (
    <Component
      className={cardClasses({ padding, radius, interactive, className })}
      {...rest}
    />
  );
}
