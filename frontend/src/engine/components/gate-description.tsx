/**
 * §7, FR-405: a gate's reviewer copy, from the gate's `description` in its definition (never frontend copy). Plain
 * text: line breaks kept, nothing rendered as HTML or markdown.
 */
export function GateDescription({ text }: { text: string }) {
  return (
    <p className="whitespace-pre-wrap break-words text-sm" data-testid="gate-description">
      {text}
    </p>
  )
}
