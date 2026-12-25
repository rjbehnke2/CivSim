# Kleio QA plan

**Goal:** every version you play is free of major bugs, runs smoothly, makes sense to a new player and feels believable, in that order.
Approved by the owner on 2026-12-24. The tester's brief is `.claude/agents/gameplay-tester.md`, the tools are in `docs/DESIGN.md` 6.40, open issues and decisions in `LEDGER.md`.

## In place now
- Automated tests, one command (`tools/check.sh`): simulation checks, unit tests, a random-play fuzzer, interface checks in all three skins, then a stress test.
- Gameplay tester agent: plays whole games through the real window; its first run is under way.
- Ledger and reports in `docs/qa/`: open issues, questions for you, your decisions.
- Stall log in the game, to explain any future freeze.

## When it runs: ask first
- Nothing here runs by itself after a commit or a push. Claude asks the owner whether to run it, and waits for the answer.
- The question says what changed, what Claude would run and why, and about how long it takes: the quick check (about 4 minutes), the full check (about 15), or a playtest (an hour or more).
- Good moments to ask: a feature or a batch of fixes is finished, before merging to `main`, before a release.
- If the answer is no, Claude carries on and says plainly in its summary what was not tested.
- While working on a change, Claude still runs the few tests that cover that change.

## Release bar
- No open major bugs; no lost or damaged saves; saves from earlier versions open.
- No ordinary frame over 250 ms, no load step over 1 s, no stalls, memory steady.
- Every goal can be won and lost; all three skins readable at 1024x640, 1600x1000 and 1920x1080.
- Every question that affects the release has your answer.

## Fix or ask
- The tester fixes clear faults, each with a test that fails without the fix.
- Rules, balance, pacing, layout, style and save format wait for your decision.

## Realism (priority 4, report only)
- Question: would someone who knows history find this believable, given the game's simplified world?
- People: ages, marriages, births, lifespans, careers, motives and names that fit together.
- Populations: growth, famine and plague deaths, recovery times, town sizes.
- Realms and wars: how often wars start, how long they last, their losses, how realms rise and fall.
- Faith, technology and trade: how fast they spread, in what order, and whether prices and goods follow events.
- Cause and effect: does each "Why?" give a reason a person would accept?
- Method: watch single stories in play, and measure many worlds with `Sim.Cli` (`analyze`, `batch`), so one odd case isn't taken for a pattern.
- Each finding says what happens, how often, what history suggests (with a source, or marked as judgement), and options with their effect on play.
- The tester never changes these itself: you choose between realistic, fun and simple. Choices go in the ledger. Plain errors, such as someone acting after their death, count as bugs.
- First to check: the start screen's world (seed 738240579) lost about a fifth of its people in its first year.

## To do, in order
1. Finish making the interface checks safe to run side by side: the first full run had 3 failures. The two save ones came from a shared temp file (fix committed, not yet rerun side by side); the third was a timing check on a busy Mac (fixed too). Both await a full side-by-side run.
2. Realism is in the tester's brief; run it as its own pass after the first playtest.
3. Review the tester's first report; you answer its questions; merge `gameplay-qa`.
4. Simulation tests on GitHub, started by hand when the owner says so.
5. Compare screenshots of each skin with approved ones.
6. Record load and frame times per version, to catch slow drift.
7. Balance report: hundreds of games per goal, checked against its Gentle, Fair or Hard label.
8. Keep a set of saves from each version and check they still open.
9. "Report a problem" button: bundles save, log and screenshot for the player to send.
10. Watch two or three real people play, without helping.

## Not covered yet
- Full-screen play (the setting your freeze happened in), other Macs, sound judged by ear, and accessibility such as colour blindness and text size.

## For you to decide
- Is the release bar right, and should items 4 to 10 all be done, in this order?
