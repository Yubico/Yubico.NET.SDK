---
name: tool-jira-create
description: Use when creating bugs, tasks, stories, or epics in Jira
---

# Jira Issue Create

## Overview

Creates an issue in Jira Cloud through the REST API v3, with the script beside this skill.

**Core principle:** Create the issue with the right type and parent from the start; write its text with
`docs-write-change-notes`.

## Use when

**Use this skill when:**
- Creating a new Jira issue (Bug, Task, Story, Epic, Sub-task)
- Turning requirements or TODOs into tracked work items

**Don't use when:**
- The issue may already exist (search first with `tool-jira-search`)
- Changing an existing issue (use `tool-jira-update`)

## Prerequisites

The script reads `JIRA_DOMAIN`, `JIRA_EMAIL` and `JIRA_TOKEN` from the environment. Bun also loads them
from a `.env` file in the working directory; copy [`.env.example`](../../../.env.example) to `.env` at the
repository root and run the script from there. If the command fails with an authentication error, ask
the user to check these values.

Write the summary and description with `docs-write-change-notes`
(`.claude/skills/docs-write-change-notes/SKILL.md`).

## Usage

```bash
bun run .claude/skills/tool-jira-create/tool-jira-issue-create.ts \
  --project <KEY> \
  --summary "<TITLE>" \
  [--type <TYPE>] \
  [--desc "<DESCRIPTION>"] \
  [--labels "<LABEL1,LABEL2>"] \
  [--parent "<PARENT-KEY>"]
```

## Arguments

| Argument | Required | Default | Description |
|----------|----------|---------|-------------|
| `--project` | Yes | - | Project key (e.g., `YESDK`) |
| `--summary` | Yes | - | Issue title/summary |
| `--type` | No | `Task` | Issue type: `Bug`, `Story`, `Epic`, `Task`, `Sub-task` |
| `--desc` | No | - | Issue description (plain text) |
| `--labels` | No | - | Comma-separated labels; `jira-agent-skill-automation` is always added |
| `--parent` | No | - | Parent issue key (e.g., `YESDK-123`): the parent of a `Sub-task` (required), or the Epic of a Story, Task or Bug |

## Examples

### Create a Task
```bash
bun run .claude/skills/tool-jira-create/tool-jira-issue-create.ts \
  --project YESDK \
  --summary "Implement SCP03 key derivation"
```

### Create a Bug with Description
```bash
bun run .claude/skills/tool-jira-create/tool-jira-issue-create.ts \
  --project YESDK \
  --type Bug \
  --summary "Chained APDU response is truncated over NFC" \
  --desc "When a chained response exceeds 256 bytes over NFC, the last chunk is missing."
```

### Create with Custom Labels
```bash
bun run .claude/skills/tool-jira-create/tool-jira-issue-create.ts \
  --project YESDK \
  --summary "Refactor SCP03 implementation" \
  --labels "refactoring,security"
```

### Create a Subtask
```bash
bun run .claude/skills/tool-jira-create/tool-jira-issue-create.ts \
  --project YESDK \
  --type Sub-task \
  --parent YESDK-123 \
  --summary "Implement key derivation function"
```

## Choosing the Issue Type

- `Bug` - Defects, broken functionality
- `Task` - Technical work, chores
- `Story` - User-facing features
- `Epic` - Large initiatives (multiple stories)
- `Sub-task` - Child task of a parent issue (requires `--parent`)

To put a Story, Task or Bug under an Epic, pass the Epic's key as `--parent`. `tool-jira-update` sets the
same field on an existing issue.

## Output

On success:
```
[Drafting Issue] Project: YESDK | Type: Task | Summary: "Implement SCP03 key derivation" | Labels: [jira-agent-skill-automation]
Success! Issue Created: YESDK-123
Link: https://your-company.atlassian.net/browse/YESDK-123
```

On failure, the script prints the Jira API error response.

## Verification

- [ ] The output shows `Success! Issue Created:` with the new key
- [ ] The issue has the intended type and, for a subtask, parent

## Related Skills

- `tool-jira-search` - check whether the issue already exists
- `tool-jira-update` - change, transition or link the issue
- `docs-write-change-notes` - the summary and description text

## References

- [Jira REST API v3 - Create Issue](https://developer.atlassian.com/cloud/jira/platform/rest/v3/api-group-issues/#api-rest-api-3-issue-post)
- [Atlassian Document Format (ADF)](https://developer.atlassian.com/cloud/jira/platform/apis/document/structure/)
