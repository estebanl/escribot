import type {
  InputHTMLAttributes,
  ReactNode,
  SelectHTMLAttributes,
  TextareaHTMLAttributes,
} from "react";
import { cn } from "./cn";

export interface FieldProps {
  label?: ReactNode;
  htmlFor?: string;
  hint?: ReactNode;
  error?: ReactNode;
  className?: string;
  children: ReactNode;
}

export function Field({ label, htmlFor, hint, error, className, children }: FieldProps) {
  return (
    <div className={cn("space-y-1.5", className)}>
      {label && (
        <label htmlFor={htmlFor} className="block text-label font-medium text-ink">
          {label}
        </label>
      )}
      {children}
      {error ? (
        <p role="alert" className="text-caption text-danger">
          {error}
        </p>
      ) : hint ? (
        <p className="text-caption text-ink-muted">{hint}</p>
      ) : null}
    </div>
  );
}

export interface InputProps extends Omit<InputHTMLAttributes<HTMLInputElement>, "size"> {
  fieldSize?: "sm" | "md";
}

export function Input({ fieldSize = "md", className, ...rest }: InputProps) {
  return (
    <input
      className={cn("field w-full", fieldSize === "sm" && "field-sm", className)}
      {...rest}
    />
  );
}

export interface SelectProps extends Omit<SelectHTMLAttributes<HTMLSelectElement>, "size"> {
  fieldSize?: "sm" | "md";
}

export function Select({ fieldSize = "md", className, ...rest }: SelectProps) {
  return (
    <select
      className={cn("field w-full", fieldSize === "sm" && "field-sm", className)}
      {...rest}
    />
  );
}

export interface TextareaProps extends TextareaHTMLAttributes<HTMLTextAreaElement> {
  fieldSize?: "sm" | "md";
}

export function Textarea({ fieldSize = "md", className, ...rest }: TextareaProps) {
  return (
    <textarea
      className={cn("field w-full", fieldSize === "sm" && "field-sm", className)}
      {...rest}
    />
  );
}
