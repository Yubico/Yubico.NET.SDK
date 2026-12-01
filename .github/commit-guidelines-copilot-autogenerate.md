Source: `docs/COMMIT_GUIDELINES.md` §5, Commit Message Format. VS Code reads this file on its own, so it repeats those rules here; if the two differ, `docs/COMMIT_GUIDELINES.md` is correct.

# Commit message rules

## Subject line

- Use Conventional Commits: `<type>(<scope>): <description>`.
- Types: `feat`, `fix`, `docs`, `test`, `refactor`, `chore`.
- Describe what changed, not why. Give a reason only if it was stated in the instructions.
  - BAD: `refactor(api): rename X to improve clarity`
  - GOOD: `refactor(api): rename X to Y`
- For a breaking change, put `!` after the scope, for example `feat(piv)!: ...`, and add a `BREAKING CHANGE:` trailer.

## Body

- A small change needs only the subject line.
- Otherwise add a blank line, then a short paragraph for people: what was wrong, described by its effect, and what changes. Usually two to five sentences.
- Then a line `Agent notes:` followed by `- ` bullets with the exact detail a reviewer or another agent needs: ticket keys, `file:line` references, exact inputs and outputs, evidence, and what was not verified.
- Never include PINs, keys, tokens or other secrets.

## Trailers

- Trailers go at the end of the message, after a blank line.
- `Complexity-Justification: <Type.Method>: <reason>` when keeping a method that the complexity check marks
  new or worse; `dotnet toolchain.cs -- complexity` prints the line to copy.
- `BREAKING CHANGE: <what callers must change>`, with `!` after the scope in the subject.

## Example

```text
fix(core): derive RSA private key size from modulus (YESDK-1670)

Some valid RSA private keys were rejected or reported as the wrong
size because the size came from a private key component. The size now
comes from the modulus, ignoring leading zero bytes.

Agent notes:
- 127-byte DP gave 2032 bits; 192-byte padded DP gave RSA-3072.
- Plain Modulus.Length also fails with leading zeros (2056 bits).
- Perturbation test now uses a fixed short-DP key.
```
