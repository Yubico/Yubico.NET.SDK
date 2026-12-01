---
name: tool-jira-search
description: Use when finding issues by filters or discovering project status names
---

# Jira Issue Search

## Use when

- Searching for issues by project, status, assignee, or text
- Discovering valid status names for a project
- Finding active work items
- Verifying issue existence before operations

A strict search tool that builds valid JQL from your inputs.

## Prerequisites
- `JIRA_DOMAIN`
- `JIRA_EMAIL`
- `JIRA_TOKEN`

## Usage

```bash
bun run .claude/skills/jira-issue-search/jira-issue-search.ts \
  [--project <KEY>] \
  [--key <ISSUE_KEY[,ISSUE_KEY...]>] \
  [--status "<STATUS>"] \
  [--exclude-status "<STATUS>"] \
  [--assignee "<USER>"] \
  [--text "<KEYWORDS>"] \
  [--limit <NUM>] \
  [--token <NEXT_PAGE_TOKEN>]

```

## Output & Interpretation
The output is a JSON object with two top-level keys: meta and issues.

### Example Response:


```json

{
  "meta": {
    "count": 10,
    "next_token": "CnZw..." 
  },
  "issues": [
    {
      "key": "YESDK-101",
      "summary": "Crash on startup",
      "status": "Review",
      "description": "...",
      "comments": [...]
    }
  ]
}
```

### Agent Logic
- Pagination: Check meta.next_token. If it is not null, there are more results. Ask the user if they want to see the next page. If yes, run the exact same command again, adding --token "CnZw...".

- Context Loading: The description and comments are already flattened to plain text. Read these to understand the task before generating code.

- Status Check: Verify the status field of the returned issues. If you expected "In Progress" but see "Review", adjust your mental model of the ticket's state.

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
