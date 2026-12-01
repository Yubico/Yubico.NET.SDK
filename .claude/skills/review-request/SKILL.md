---
name: review-request
description: Use when a feature is complete or before merging - reviews the diff with the embedded reviewer prompt
---

# Requesting Code Review

## Overview

Review a diff with a fresh agent or session, using the reviewer prompt below, before the problems in it
spread into later work.

**Core principle:** Review early, review often.

## Use when

**Always:**
- After completing a feature
- Before merging into the base branch (`yubikit`, or the `yubikit-*` branch the work was cut from, for v2)

**Also useful:**
- When stuck and you need a fresh perspective
- Before a large refactoring, as a baseline
- After fixing a complex bug

## How to Request

**1. Get git SHAs:**
```bash
BASE_SHA=$(git rev-parse HEAD~1)  # or the whole branch: $(git merge-base HEAD origin/yubikit) (v1: origin/develop)
HEAD_SHA=$(git rev-parse HEAD)
```

**2. Run the reviewer prompt:**

Fill in the [Code Reviewer Prompt Template](#code-reviewer-prompt-template) and run it in a fresh agent or session.

**Template placeholders:**
- `{WHAT_WAS_IMPLEMENTED}` - What you just built
- `{PLAN_OR_REQUIREMENTS}` - What it should do
- `{BASE_SHA}` - Starting commit
- `{HEAD_SHA}` - Ending commit

**3. Act on feedback** with the `review-receive` skill:
- Fix Critical issues immediately
- Fix Important issues before proceeding
- Note Suggestions for later
- Push back if the reviewer is wrong, with reasoning

## Code Reviewer Prompt Template

```markdown
You are a Senior Code Reviewer. Review the implementation against requirements.

## What Was Implemented
{WHAT_WAS_IMPLEMENTED}

## Requirements/Plan
{PLAN_OR_REQUIREMENTS}

## Changes to Review
Base: {BASE_SHA}
Head: {HEAD_SHA}

Review using: git diff {BASE_SHA}..{HEAD_SHA}

## Your Job

1. **Plan Alignment Analysis**:
   - Compare implementation against requirements
   - Identify deviations (justified improvements or problems?)
   - Verify all planned functionality implemented

2. **Code Quality Assessment**:
   - Adherence to the root `CLAUDE.md` and the `CLAUDE.md` of each module the diff touches
   - Error handling, type safety, defensive programming
   - Code organization, naming, maintainability
   - Test coverage and quality

3. **Architecture and Design**:
   - SOLID principles and architectural patterns
   - Separation of concerns, loose coupling
   - Integration with existing systems

4. **Issue Categorization**:
   - **Critical** (must fix): Breaks functionality, security issues
   - **Important** (should fix): Quality issues, missing tests
   - **Suggestions** (nice to have): Style, minor improvements

## Output Format

**Strengths:**
- [What was done well]

**Issues:**
- Critical: [list]
- Important: [list]
- Suggestions: [list]

**Assessment:** [Ready to proceed / Needs fixes first]
```

## Example

```
[Finished adding PIN retry reporting to the PIV session, in two commits on the branch]

BASE_SHA=$(git merge-base HEAD origin/yubikit)
HEAD_SHA=$(git rev-parse HEAD)

[Run the filled-in template in a fresh agent or session]

[Reviewer returns]:
  Strengths: Behavior tests for each retry count
  Issues:
    Important: PIN buffer not cleared when VerifyPinAsync throws
    Suggestions: Magic number 3 for the default retry count
  Assessment: Needs fixes first

[Fix the Important issue, re-run the tests, then continue]
```

## Red Flags

**Never:**
- Skip review because "it's simple"
- Ignore Critical issues
- Proceed with unfixed Important issues
- Argue with valid technical feedback

**If reviewer wrong:**
- Push back with technical reasoning
- Show code/tests that prove it works
- Request clarification

## Verification

- [ ] The reviewer read the whole diff from `BASE_SHA` to `HEAD_SHA`
- [ ] Every Critical and Important issue is fixed, or answered with technical reasoning
