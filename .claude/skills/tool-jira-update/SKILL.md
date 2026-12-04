---
name: tool-jira-update
description: Use when editing, transitioning, commenting, or reassigning Jira issues
---

# Jira Issue Update

## Overview

Changes an existing Jira issue with the script beside this skill: its summary, description, parent,
status, assignee, or a new comment.

**Core principle:** Use exact status names, and remember that `--desc` replaces the whole description.

## Use when

**Use this skill when:**
- Changing an issue's status (moving it through the workflow)
- Editing the summary or description
- Adding a comment
- Linking an issue to an Epic or parent, or unlinking it
- Reassigning an issue

**Don't use when:**
- Creating an issue (use `tool-jira-create`)
- Removing an issue (use `tool-jira-delete`)

Write comments and descriptions with `docs-write-change-notes` (`.claude/skills/docs-write-change-notes/SKILL.md`).

## Prerequisites

The script reads `JIRA_DOMAIN`, `JIRA_EMAIL` and `JIRA_TOKEN` from the environment. Bun also loads them
from a `.env` file in the working directory; copy [`.env.example`](../../../.env.example) to `.env` at the
repository root and run the script from there. If the command fails with an authentication error, ask
the user to check these values.

## Usage

```bash
bun run .claude/skills/tool-jira-update/tool-jira-issue-update.ts \
  --key <ISSUE_KEY> \
  [--summary "<NEW_TITLE>"] \
  [--desc "<NEW_DESCRIPTION>"] \
  [--status "<STATUS>"] \
  [--parent "<PARENT_KEY>"] \
  [--comment "<TEXT>"] \
  [--assignee "<me|unassigned|ACCOUNT_ID>"]
```

## Arguments

| Argument | Description | Example |
| --- | --- | --- |
| `--key` | **Required.** The Jira issue key. | `YESDK-123` |
| `--summary` (or `--title`) | Replace the issue title. | `Fix race condition` |
| `--desc` (or `--description`) | Replace the whole description. | `Updated steps...` |
| `--parent` | Link to an Epic or parent issue. Pass `""` to unlink. | `YESDK-40` |
| `--status` | Move the issue to this status, or through the transition with this name. | `In Progress` |
| `--comment` | Add a comment. | `Investigation complete.` |
| `--assignee` | `me`, `unassigned`, or an Atlassian account ID. | `me` |

Pass at least one argument besides `--key`. The script applies field and comment changes first, then the
assignee, then the status.

## Process

1. **Get exact status names.** Don't guess them ("Closed" or "Done"?). Run the project statuses command in
   `tool-jira-search`.
2. **Replacing the description?** `--desc` overwrites it. Read the current text with `tool-jira-search`
   (`--key <KEY>`) and pass the complete new text.
3. **Run the update.**
4. **If a transition fails** with `Cannot move to "<status>". Valid next steps: ...`, stop. The workflow
   doesn't allow that move from the current status. Move through one of the listed statuses first, or tell
   the user.

## Examples

### Link to an Epic and comment

```bash
bun run .claude/skills/tool-jira-update/tool-jira-issue-update.ts \
  --key YESDK-105 \
  --parent YESDK-40 \
  --comment "Linking this story to the main feature Epic."
```

### Move status and assign

```bash
bun run .claude/skills/tool-jira-update/tool-jira-issue-update.ts \
  --key YESDK-123 \
  --status "In Progress" \
  --assignee "me"
```

### Unlink from parent

```bash
bun run .claude/skills/tool-jira-update/tool-jira-issue-update.ts \
  --key YESDK-105 \
  --parent ""
```

## Output

On success:
```
[Batch Update] Sending changes for YESDK-123...
✅ Content/Parent updated.
✅ Assigned to: me
✅ Status changed to: Review
Update Complete! 🔗 https://your-company.atlassian.net/browse/YESDK-123
```

Only the lines for the changes you asked for appear. On failure, the script prints `❌ Error during
update:` followed by the error, for example `Cannot move to "Done". Valid next steps: "In Progress",
"Review"`.

## Verification

- [ ] The output ends with `Update Complete!`
- [ ] A `✅` line appears for each change you asked for

## Related Skills

- `tool-jira-search` - status names, and the current text of an issue
- `docs-write-change-notes` - comment and description text
