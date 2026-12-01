---
name: tool-jira-delete
description: Use when permanently removing a Jira issue - irreversible action
---

# Jira Issue Delete

## Overview

Permanently deletes a Jira issue, and optionally its subtasks, with the script beside this skill. There
is no undo.

**Core principle:** Confirm the issue key and summary with the user before deleting.

## Use when

**Use this skill when:**
- Deleting a Jira issue the user asked to remove
- Cleaning up duplicate or erroneous issues
- Removing test issues created by automation

**Don't use when:**
- The issue should be closed rather than removed (transition it with `tool-jira-update`)

## Prerequisites

The script reads `JIRA_DOMAIN`, `JIRA_EMAIL` and `JIRA_TOKEN` from the environment. Bun also loads them
from a `.env` file in the working directory; copy [`.env.example`](../../../.env.example) to `.env` at the
repository root and run the script from there. If the command fails with an authentication error, ask
the user to check these values.

## Usage

```bash
bun run .claude/skills/tool-jira-delete/tool-jira-issue-delete.ts --key <KEY> [--recursive]
```

| Argument | Required | Description |
|----------|----------|-------------|
| `--key` | Yes | The key of the issue to delete, e.g. `YESDK-123` |
| `--recursive` | No | Also delete the issue's subtasks. Required if it has any |

## Process

1. **Confirm the issue.** Look it up with `tool-jira-search` (`--key <KEY>`) and check that its summary
   matches what the user asked to delete.
2. **Delete it.**
   ```bash
   bun run .claude/skills/tool-jira-delete/tool-jira-issue-delete.ts --key YESDK-123
   ```
3. **If it has subtasks,** the script fails with
   `Error: This issue has subtasks. You must use the --recursive flag to delete it.` Ask the user: "The
   issue has subtasks. Should I delete all of them?" Run with `--recursive` only after they confirm, or
   when they explicitly asked to delete the issue with its subtasks.
   ```bash
   bun run .claude/skills/tool-jira-delete/tool-jira-issue-delete.ts --key YESDK-123 --recursive
   ```

## Output

On success:
```
[Delete] Attempting to delete YESDK-123 (Recursive: false)...
✅ Success! Issue YESDK-123 has been deleted.
```

`Error: Issue not found. It may have already been deleted.` means the key does not exist or the issue is
already gone; check the key with the user rather than retrying. Other failures print the Jira API error.

## Verification

- [ ] The output shows `Success! Issue <KEY> has been deleted.`

To try the script without touching a real issue, create a throwaway issue with `tool-jira-create`, then
delete it by the key that command prints.

## Related Skills

- `tool-jira-search` - confirm the issue before deleting it
- `tool-jira-create` - create a throwaway issue for a test run
