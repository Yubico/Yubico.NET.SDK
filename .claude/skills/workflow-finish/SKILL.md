---
name: finish-branch
description: Use when implementation is complete and tests pass - guides merge, PR, or cleanup decisions
---

# Finishing a Development Branch

## Use when

- All implementation tasks are complete
- Tests are passing
- Ready to integrate work into its base branch (`yubikit` for v2)
- Need to decide: merge locally, create PR, keep as-is, or discard

## Overview

Guide completion of development work by presenting clear options and handling chosen workflow.

**Core principle:** Verify tests → Present options → Execute choice → Clean up.

**Announce at start:** "I'm using the finishing-a-development-branch skill to complete this work."

## The Process

### Step 1: Verify Tests

**Before presenting options, verify tests pass:**

```bash
# Run project's test suite
dotnet test Yubico.YubiKit.sln
```

**If tests fail:**
```
Tests failing (<N> failures). Must fix before completing:

[Show failures]

Cannot proceed with merge/PR until tests pass.
```

Stop. Don't proceed to Step 2.

**If tests pass:** Continue to Step 2.

### Step 2: Determine Base Branch

v2 work (this rewrite) branches from `yubikit` or a `yubikit-*` branch; v1 work from `develop`. The two
lines share no history, so git tells them apart (full check: the `stack` skill, step 1):

```bash
git fetch -q origin
git merge-base HEAD origin/yubikit >/dev/null 2>&1 && echo "v2: base is yubikit (or the yubikit-* branch it was cut from)" \
  || { git merge-base HEAD origin/develop >/dev/null 2>&1 && echo "v1: base is develop"; }
```

Never merge or target v2 work into `develop` or `main`. Ask only if the branch was cut from a `yubikit-*`
branch and you cannot tell which one.

### Step 3: Present Options

Present exactly these 4 options:

```
Implementation complete. What would you like to do?

1. Merge back to <base-branch> locally
2. Push and create a Pull Request
3. Keep the branch as-is (I'll handle it later)
4. Discard this work

Which option?
```

**Don't add explanation** - keep options concise.

### Step 4: Execute Choice

#### Option 1: Merge Locally

```bash
# Switch to base branch
git checkout <base-branch>

# Pull latest
git pull

# Merge feature branch
git merge <feature-branch>

# Verify tests on merged result
dotnet test Yubico.YubiKit.sln

# If tests pass
git branch -d <feature-branch>
```

#### Option 2: Push and Create PR

```bash
# Push branch
git push -u origin <feature-branch>

# Create PR: write the description with write-change-notes (GitHub PR description format).
# Base is yubikit, or the yubikit-* branch the work was cut from.
gh pr create --base yubikit --title "<title>" --body "$(cat <<'EOF'
<PR description from write-change-notes>
EOF
)"
```

#### Option 3: Keep As-Is

Report: "Keeping branch <name>."

**Don't cleanup.**

#### Option 4: Discard

**Confirm first:**
```
This will permanently delete:
- Branch <name>
- All commits: <commit-list>

Type 'discard' to confirm.
```

Wait for exact confirmation.

If confirmed:
```bash
git checkout <base-branch>
git branch -D <feature-branch>
```

## Quick Reference

| Option | Merge | Push | Cleanup Branch |
|--------|-------|------|----------------|
| 1. Merge locally | ✓ | - | ✓ |
| 2. Create PR | - | ✓ | - |
| 3. Keep as-is | - | - | - |
| 4. Discard | - | - | ✓ (force) |

## Common Mistakes

**Skipping test verification**
- **Problem:** Merge broken code, create failing PR
- **Fix:** Always verify tests before offering options

**Open-ended questions**
- **Problem:** "What should I do next?" → ambiguous
- **Fix:** Present exactly 4 structured options

**No confirmation for discard**
- **Problem:** Accidentally delete work
- **Fix:** Require typed "discard" confirmation

## Red Flags

**Never:**
- Proceed with failing tests
- Merge without verifying tests on result
- Delete work without confirmation
- Force-push without explicit request

**Always:**
- Verify tests before offering options
- Present exactly 4 options
- Get typed confirmation for Option 4

## Integration

**Called by:**
- **subagent-driven-development** (Step 7) - After all tasks complete
- **executing-plans** (Step 5) - After all batches complete
