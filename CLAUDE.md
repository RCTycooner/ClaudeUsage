# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A small Windows desktop widget that shows Claude plan usage, as reported by Claude Code's `/usage` command.

- Lives in the system tray; tray icon menu shows/hides the window and exits the app.
- The window is small, borderless, and draggable by its body (no title bar).
- User can toggle "stay on top" (`Topmost`); persist that setting and the window position between runs.
- Closing the window hides it to the tray; it does not exit the app.

## Git / Shell Conventions

### Git commits on Windows

Never pass multi-line or quoted commit messages inline through PowerShell 5.1. It splits the message at embedded quotes. Always write the message to a temp file and run `git commit -F <file>`.

### Line endings

This repo uses CRLF. Do not use `sed -i` or ad-hoc Python/PowerShell rewrite scripts on tracked files. They strip CRs and mangle encoding. Use the Edit/Write tools instead. If you must script edits, preserve CRLF and UTF-8, then check `git diff` for whole-file line-ending changes before committing.

## Tooling Environment

### Worktree guard and sandbox

The path-isolation guard misreads inline commands that contain `D:/Git-Tom` paths, and it refuses compound commands and heredocs. For anything non-trivial, write a script file and run that instead. When launching subagents for parallel work, use worktree isolation (`isolation: worktree`). Do not hand-create worktrees for agents, because they cannot write to them.

## Stack

- C# / .NET 10, WPF, Windows-only (`net10.0-windows`). No cross-platform abstractions needed.
- Tray icon: WinForms `NotifyIcon` (`<UseWindowsForms>true</UseWindowsForms>`) or a small tray library — WPF has no built-in tray support. Watch for `Application`/`MessageBox` type ambiguities between WPF and WinForms namespaces.

## Usage data

- Source is Claude Code's `/usage` output. **How the app obtains it (invoking the CLI, parsing output, or something else) is not decided yet** — ask before committing to an approach; don't invent an API.
- Keep fetching/parsing behind its own class so the source can be swapped, and poll on a timer rather than per UI event.

## Gotchas

- A running instance locks its `.exe`, so `dotnet build` fails while the widget is open. Use `/run-widget`, or kill the process before building.

## Workflow

- GitHub, PR-based: work on a feature branch, never commit directly to `main`.
- Test first. Before implementing a fix or a new feature, write tests that cover the expected behaviour (for a bug: a test that reproduces it), run them, and confirm they fail for the expected reason. Only then start the implementation, and finish with those tests green. Commit the tests together with the fix.
- No test needed for changes without testable code: docs, config, generated files. Say so in the PR description. If a fix can't be tested in a reasonable way, say why in the PR description instead of skipping silently.
- Clean up your local worktrees. When the work in a worktree under `.claude/worktrees/` is done (changes merged or pushed, PR created, or work abandoned), remove it before you finish:
  - First check that nothing would be lost: `git -C <worktree> status --porcelain` prints nothing, and `git -C <worktree> rev-list HEAD --not --remotes` prints nothing. If either prints something, don't use `--force`: push it, or keep the worktree and tell the user what is still in it.
  - Then, from outside the worktree: `git worktree remove .claude/worktrees/<name>` followed by `git worktree prune`. A session that entered the worktree with EnterWorktree first leaves it with ExitWorktree `action: "keep"`, because `"remove"` also deletes the branch, and then runs the `git worktree remove`. Windows can't delete the directory a shell is still in.
  - Subagents started with `isolation: "worktree"`: the session that started the subagent removes the worktree after it has the result and the subagent's branch is pushed, not the subagent itself. The same goes for throwaway worktrees (detached checkouts for comparisons, perf runs, reviews).
  - Keep the local branch; only the worktree goes.
  - Don't remove worktrees you didn't create, or worktrees locked by a running session.

### Merge to main checklist

1. Build and run all tests on the branch. Never merge unbuilt code.
2. Run `git worktree list` and check which branch is checked out in the main folder before updating local main.
3. Merge, then push main unless told otherwise.
4. Report the merge commit hash and say explicitly whether it was pushed.
5. Remove the merged worktree and branch.
