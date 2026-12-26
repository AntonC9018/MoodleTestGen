# CodingRules guidance

Judgments the analyzers can't make.

## Review duplication by meaning

Share a helper only when the sites express the same operation and policy. Otherwise keep them
separate, with distinct names or a narrow suppression that states the reason.

## Parameters and builders

- Put values forwarded together through several calls or layers in one cohesive type, used by every
  layer, delegates included. Group by shared role and lifetime, never partially or in a generic
  argument bag.
- Use a builder when an operation has more than one parameter and one of them has alternative
  overload forms. Pass cancellation at execution.
- Check that every required setting of a builder is applied on every successful path, reading helper
  bodies. Keep its runtime checks; don't add analyzers or generators for this.

## Messages

- Pass a compound reporting message as a named record struct of the data to a reporting boundary,
  which renders the text. Short messages and machine strings need no record.
- Name a constant file glob as a `const`; build a varying one in a named local function.

## Formulas and conditions

- Keep a formula whole, whatever its operator count, behind a meaningful function or property. Name
  an intermediate only when it names a concept, such as `gapCount = count - 1`.
- Write an extracted condition as a local function defined before its use, or a block lambda, with
  one guard clause per check, the last included, and no Boolean variable:
  `bool IsReady() { if (!a) { return false; } if (b < c) { return false; } return true; }`.
- After code fixes, rename each `TODO_` placeholder after its domain meaning.
- Give debug assertions a meaningful message.

## Comments

Write none by default, neither `///` nor `//`; try a better name, a unit in the name or a stricter
type first. Comment only what the code can't show: a reason, a source, or a constraint, such as
call order or a value's range or reference point.
