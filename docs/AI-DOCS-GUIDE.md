# AI Documentation Guide

This document standardizes how to write AI helper files for this repository. It ensures consistent structure across skills and context files so they work effectively with Claude Code, GitHub Copilot, and other AI-powered development tools.

## Overview

| File Type | Location | Purpose |
|-----------|----------|---------|
| Skills | `.claude/skills/<name>/SKILL.md` | Reusable workflows invoked via `/skillname` |
| Root CLAUDE.md | `./CLAUDE.md` | Primary codebase context for all tools |
| Submodule CLAUDE.md | `src/<Module>/CLAUDE.md` | Module-specific context |
| Copilot Instructions | `.github/copilot-instructions.md` | GitHub Copilot entry point |

## Dependency Direction

**Context flows downstream, not upstream.**

```
docs/*                  ← Canonical documentation (humans + AI)
    ↓
CLAUDE.md (root)        ← Primary AI context, references docs/*
    ↓
src/<Module>/CLAUDE.md  ← Module-specific AI context, references root
    ↓
.github/copilot-instructions.md     ← Entry point for Copilot
.agent/rules/default-instruction.md ← Entry point for Antigravity
```

**Rules:**
- `CLAUDE.md` MAY reference `docs/*` for canonical information
- `CLAUDE.md` MUST NOT reference tool-specific files (copilot-instructions, .junie, etc.)
- Tool-specific files SHOULD reference `CLAUDE.md` as source of truth
- Skills MAY reference any documentation

## File Types

### 1. Skills (`.claude/skills/<name>/SKILL.md`)

Skills are reusable workflows that Claude Code invokes with `/skillname`. They provide step-by-step guidance for specific tasks.

**When to create a skill:**
- Task is performed repeatedly (>3 times)
- Task has a defined process with clear steps
- Task benefits from consistency across invocations
- Task is invoked explicitly by the user (e.g., `/git-commit`, `/workflow-stack`)

**Directory structure:**
```
.claude/skills/
├── {category}-{topic}/       # kebab-case with category prefix
│   └── SKILL.md              # Skill definition (required)
├── workflow-tdd/
│   └── SKILL.md
├── tool-jira-search/
│   ├── SKILL.md
│   └── tool-jira-issue-search.ts   # Supporting script (optional)
```

**Category prefixes:**

| Category | Purpose | Example |
|----------|---------|---------|
| `workflow-` | Multi-step development processes | `workflow-tdd`, `workflow-stack` |
| `tool-` | Wrapper around specific tools | `tool-jira-create`, `tool-jira-search` |
| `docs-` | Documentation creation | `docs-write-docs`, `docs-write-change-notes` |
| `domain-` | Domain-specific knowledge | `domain-build`, `domain-pinvoke-porting` |
| `git-` | Git operations | `git-commit` |
| `review-` | Code review workflows | `review-request`, `review-receive` |

**Template:**
```markdown
---
name: category-topic
description: Use when [trigger condition] - [what it does]
---

# Skill Title

## Overview

Brief description (1-2 sentences).

**Core principle:** [The guiding philosophy in one sentence]

## Use when

**Use this skill when:**
- Trigger condition 1
- Trigger condition 2

**Don't use when:**
- Exception 1
- Exception 2

## [Main Process Section]

Name this section for the domain (e.g., "The Pattern", "Red-Green-Refactor Cycle", "Core Command").

1. **Step Name**
   Description of what to do.

2. **Step Name**
   Description of what to do.

## Common Mistakes (optional)

**❌ Bad:** Description
**✅ Good:** Description

## Verification

How to confirm the skill completed successfully:
- [ ] Checklist item 1
- [ ] Checklist item 2

## Related Skills (optional)

- `skill-a` - When X
- `skill-b` - When Y
```

**Key requirements:**
- YAML frontmatter with `name` (the skill directory name) and `description` (starts with "Use when")
- `## Overview` section with **Core principle**
- `## Use when` section (lowercase "when" - Claude uses this to decide when to invoke)
- `## Verification` section with a checklist or success criteria when the skill has an outcome an agent can check (most do)
- Wording and layout follow [Agent guidance](WRITING-STYLE.md#agent-guidance)

### 2. Root CLAUDE.md (`./CLAUDE.md`)

The primary context file for all AI tools. This is the single source of truth for codebase conventions.

**Required sections:**

```markdown
# CLAUDE.md

## Quick Reference - Critical Rules

[Most important rules in bullet form - memory management, security, patterns]

## Build and Test Commands

[How to build, test, and run the project]

## Architecture

[Core components, key patterns, multi-targeting, platform specifics]

## Performance and Security Best Practices

[Memory management, crypto APIs, sensitive data handling]

## Code Style and Language Features

[EditorConfig compliance, modern C# patterns, what not to do]

## Testing

[Test philosophy, structure, guidelines]

## Git Workflow

[Branch strategy, commit discipline]

## Pre-Commit Checklist

[Final verification before committing]
```

**Key requirements:**
- Quick Reference at top for fast scanning
- Concrete code examples (not just rules)
- Decision trees for complex choices (e.g., memory management)
- "DO" and "DON'T" examples side by side
- Module reference note if submodules exist

### 3. Submodule CLAUDE.md (`src/<Module>/CLAUDE.md`)

Module-specific context that extends the root CLAUDE.md.

**Required sections:**

```markdown
# CLAUDE.md - Module Name

This file provides module-specific guidance for working in **Module.Name**.
For overall repo conventions, see the repository root [CLAUDE.md](../../CLAUDE.md).

## Module Context

[What this module does, current state, key files]

## Critical Requirements (if any)

[Security requirements, performance requirements, etc.]

## Test Infrastructure

[Module-specific test patterns, helpers, reset mechanisms]

## Common Patterns

[Patterns specific to this module with code examples]

## Firmware Version Considerations (if applicable)

[Version-dependent features]

## Known Gotchas

[Common pitfalls, edge cases, things that surprised previous developers]

## Related Modules (optional)

[Links to related modules]
```

**Key requirements:**
- ALWAYS link to root CLAUDE.md at top
- Focus on module-specific information only
- Don't duplicate root CLAUDE.md content
- Include test infrastructure details
- Document "gotchas" that aren't obvious

### 4. Tool Entry Points

These files serve as entry points for specific AI tools and should primarily reference CLAUDE.md.

**`.github/copilot-instructions.md`**
```markdown
# GitHub Copilot Instructions

## Source of Truth

**CRITICAL:** [`CLAUDE.md`](../CLAUDE.md) at the repository root is the canonical source.

## Key Documentation

| Document | Purpose |
|----------|---------|
| `CLAUDE.md` | Primary development guidelines |
| `docs/TESTING.md` | Testing infrastructure |
| `docs/COMMIT_GUIDELINES.md` | Git commit discipline |
| etc. |

## Critical Rules (brief)

[Only the most critical rules that need emphasis]

## Skills

[List available skills]
```

## Naming Conventions

| Type | Convention | Example |
|------|------------|---------|
| Skill directory | `{category}-{topic}` in kebab-case | `.claude/skills/workflow-tdd/` |
| Skill frontmatter name | Same as the skill directory | `workflow-tdd` |
| Skill file | `SKILL.md` | `.claude/skills/workflow-tdd/SKILL.md` |
| Context file | `CLAUDE.md` | Always `CLAUDE.md` |

## Writing Guidelines

This guide covers file formats only. The wording, voice and layout of skills and `CLAUDE.md` files follow
[Agent guidance](WRITING-STYLE.md#agent-guidance) in the writing style guide, and the `docs-write-docs` skill
gives the steps.

## Verification Checklist

When creating or updating AI documentation:

- [ ] **Skills** have YAML frontmatter with `name` (the skill directory name) and `description` (starts with "Use when")
- [ ] **Skills** have `## Overview` with **Core principle**
- [ ] **Skills** have `## Use when` section (lowercase)
- [ ] **Skills** with a checkable outcome have a `## Verification` section
- [ ] **Submodule CLAUDE.md** links to root CLAUDE.md at top
- [ ] **No circular references** between documentation files
- [ ] **Dependency direction** is correct (docs → CLAUDE.md → tool files)
- [ ] **Code examples** are correct and follow codebase conventions
- [ ] **No duplicate content** - link the canonical section instead of copying it ([Agent guidance](WRITING-STYLE.md#agent-guidance))

## Examples

### Good Skill: workflow-tdd

```markdown
---
name: workflow-tdd
description: Use when implementing features or fixes - write failing test first, then minimal code to pass
---

# Test-Driven Development (TDD)

## Overview

Write the test first. Watch it fail. Write minimal code to pass.

**Core principle:** If you didn't watch the test fail, you don't know if it tests the right thing.

## Use when

**Always:**
- New features
- Bug fixes
- Refactoring

**Exceptions (ask your human partner):**
- Throwaway prototypes
- Generated code

## Red-Green-Refactor Cycle

### RED - Write Failing Test

Write one minimal test showing what should happen.

### Verify RED - Watch It Fail

**MANDATORY. Never skip.**

```bash
dotnet toolchain.cs -- test --filter "FullyQualifiedName~MyTest"
```

### GREEN - Minimal Code

Write simplest code to pass the test. Don't add features beyond the test.

### REFACTOR - Clean Up

After green only: remove duplication, improve names.

## Verification

- [ ] Every new function has a test
- [ ] Watched each test fail before implementing
- [ ] All tests pass
- [ ] No warnings in output
```

### Good Submodule CLAUDE.md: SecurityDomain

```markdown
# CLAUDE.md - Security Domain Module

This file provides Claude-specific guidance for the Security Domain module.
**Read the module README first** for general documentation.
For overall repo conventions, see the repository root [CLAUDE.md](../../CLAUDE.md).

## Module Context

The Security Domain module manages YubiKey's root security application.
This is a **low-level security module** requiring careful key handling.

## Critical Security Requirements

[Specific to this module, not duplicated from root]

## Test Infrastructure

[Module-specific test helpers and patterns]

## Known Gotchas

1. **Reset is destructive**: It attempts to remove custom Security Domain keys/data; failure or cancellation can leave partial changes. Return does not verify factory state.
2. **Factory SCP03 reference**: KVN=0xFF is reserved for defaults; the first custom import replaces that set.
```

## Maintenance

This guide should be updated when:
- New file types are introduced
- Naming conventions change
- New required sections are identified
- Best practices evolve

Last updated: 2026-12-01
