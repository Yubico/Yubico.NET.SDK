---
name: tool-jira-search
description: Use when finding Jira issues by filters or discovering a project's status names
---

# Jira Issue Search

## Overview

Searches Jira issues with JQL built from the options you pass, and lists a project's status names, with
the scripts beside this skill.

**Core principle:** Filter narrowly, and use the exact status names the project defines.

## Use when

**Use this skill when:**
- Searching for issues by project, key, type, status, assignee, or text
- Finding the valid status names for a project
- Finding active work items
- Checking that an issue exists before changing or deleting it

**Don't use when:**
- Creating or changing an issue (use `tool-jira-create` or `tool-jira-update`)

## Prerequisites

The scripts read `JIRA_DOMAIN`, `JIRA_EMAIL` and `JIRA_TOKEN` from the environment. Bun also loads them
from a `.env` file in the working directory; copy [`.env.example`](../../../.env.example) to `.env` at the
repository root and run the scripts from there. If a command fails with an authentication error, ask
the user to check these values.

## Usage

```bash
bun run .claude/skills/tool-jira-search/tool-jira-issue-search.ts \
  [--project <KEY>] \
  [--key <ISSUE_KEY[,ISSUE_KEY...]>] \
  [--type "<ISSUE_TYPE>"] \
  [--status "<STATUS[,STATUS...]>"] \
  [--exclude-status "<STATUS[,STATUS...]>"] \
  [--assignee "<me|unassigned|ACCOUNT_ID>"] \
  [--text "<KEYWORDS>"] \
  [--limit <NUM>] \
  [--token <NEXT_PAGE_TOKEN>]
```

Pass at least one of `--project`, `--key`, `--status`, `--exclude-status`, `--assignee` or `--text`; the
script refuses an unfiltered search. Filters are combined with AND, newest-updated first, 10 results per
page unless you pass `--limit`. The generated JQL is printed to stderr.

```bash
# Open work in a project
bun run .claude/skills/tool-jira-search/tool-jira-issue-search.ts --project YESDK --exclude-status "Closed"

# One issue by key
bun run .claude/skills/tool-jira-search/tool-jira-issue-search.ts --key YESDK-101
```

## Output

The output is a JSON object with two top-level keys, `meta` and `issues`:

```json
{
  "meta": {
    "count": 10,
    "next_token": "CnZw..."
  },
  "issues": [
    {
      "key": "YESDK-101",
      "type": "Bug",
      "status": "Review",
      "priority": "Medium",
      "summary": "Crash on startup",
      "assignee": "Unassigned",
      "description": "...",
      "comments": [...]
    }
  ]
}
```

When nothing matches, the output is `{ "message": "No issues found", "issues": [] }`.

- **Pagination:** If `meta.next_token` is not null, there are more results. Ask the user whether they want
  the next page; if so, run the same command again with `--token "<next_token>"`.
- **Context:** `description` and the last three `comments` are already flattened to plain text. Read them
  to understand the task before writing code.
- **Status:** Check each issue's `status`. If you expected "In Progress" but see "Review", the ticket is
  further along than you assumed.

## Project statuses

To find the valid status names for a project, run:

```bash
bun run .claude/skills/tool-jira-search/tool-jira-get-project-statuses.ts --project <KEY>
```

The output lists each status once, with its `name` and its Jira status category (`To Do`, `In Progress` or
`Done`):

```json
{
  "project": "YESDK",
  "total_unique_statuses": 3,
  "statuses": [
    { "name": "Closed", "category": "Done" },
    { "name": "Review", "category": "In Progress" },
    { "name": "Todo", "category": "To Do" }
  ]
}
```

Use `category` to decide what a status means: for open or active work, take the statuses in `To Do` and
`In Progress`; for finished work, `Done`. Pass the exact `name` to `--status` or `--exclude-status` here
(several names separated by commas, for example `--status "Todo, Review"`) and to `--status` in
`tool-jira-update`.

## Verification

- [ ] The command printed JSON, not a `Jira API Error`
- [ ] Every status name you filtered on came from the project statuses command

## Related Skills

- `tool-jira-update` - change, transition or comment on the issues you found
- `tool-jira-create` - create an issue when none exists
