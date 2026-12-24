# QA ledger

What testing has found that is still open, and what the owner has decided. The gameplay tester (`.claude/agents/gameplay-tester.md`) reads this first and keeps it current. An answered question is not asked again.

## Questions for the owner

| # | Asked | Question | Answer |
|---|---|---|---|
| Q1 | 2026-12-24 | Should the game say which levers help the goal, and warn when it is at risk? | |
| Q2 | 2026-12-24 | Should acts matter more in Keep the flame, No dark age, Peace and One land? (wins idle / with a bot: 63/63, 50/54, 38/46, 8/17%) | |
| Q3 | 2026-12-24 | Is The great city too easy with repeated good years? | |
| Q4 | 2026-12-24 | Where should the levers be on a town's page? They are below the fold, and the first hint points at them | |
| Q5 | 2026-12-24 | What should Your hand show first: the list, or nothing chosen? | |
| Q6 | 2026-12-24 | Should the score reward thrift? | |
| Q7 | 2026-12-24 | Which names to block? (list in the report) | |
| Q8 | 2026-12-24 | Should rewording a goal or lever make old saves replay on loading? | |

## Known issues

| # | Found | Priority | Issue | Where, seed, moves |
|---|---|---|---|---|
| K1 | 2026-12-24 | 3 | Greek Vase: role marks in the People view are about 6 px and hard to tell apart | vase, People view, 1600x1000 |
| K2 | 2026-12-24 | 3 | Greek Vase: a selected town's name can lie over a neighbour's disc where towns are crowded | vase |
| K3 | 2026-12-24 | 2 | Around year 1,000 at top speed the game draws about 15 frames a second (no frame over 170 ms). 2026-12-24: the same at year 200 and year 1,700, so probably the time allowed per frame and not age | soak, seed 11; seed 7 |
| K4 | 2026-12-24 | 2 | A long replay on loading can't be cancelled | a save whose snapshots don't fit |
| K5 | 2026-12-24 | 2 | Autosave writes 47 to 70 MB every few seconds in a very old world at top speed | seed 7, after year 900 |
| K6 | 2026-12-24 | 3 | Now and then a frame over 250 ms at top speed in old worlds: 258 ms once after loading an old save; 5 frames, worst 489 ms, in one soak of three. Cause unknown | seed 7, year 992; soak, seed 1, years 600 to 800 |
| K7 | 2026-12-24 | 3 | Search does not find the dead; names in Why? are not links | seed 7 |
| K8 | 2026-12-24 | 3 | A new standing order starts as "if famine, then drought" | Fate levers |
| K9 | 2026-12-24 | 3 | Time runs on behind the win or lose banner | any goal |
| K10 | 2026-12-24 | 3 | The Trade view marks every trading link as dangerous (cause not checked) | seed 7 |
| K11 | 2026-12-24 | 3 | Faiths legend: a dot for a star; Trade: "market town since year -54" | Faiths, Trade |

## Decided

| Date | Decision |
|---|---|
| 2026-12-24 | Atlas is the default skin; the looks and the music of all three skins are approved as they are |
