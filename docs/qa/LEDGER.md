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
| Q9 | 2026-12-24 | Realism: should great realms fall (split at disputed successions, strain with size)? One realm holds nearly the whole world by year 1,000 | Yes: split at disputed successions first (2026-12-24) |
| Q10 | 2026-12-24 | Realism: should offices have age ranges? 98% of high priests, 93% of generals and 87% of rulers take office before 30 | Yes, a range for each office (2026-12-24) |
| Q11 | 2026-12-24 | Realism: who should be notable? 7 in 10 are high priests | Leading priests only, then governors, landowners and scholars. Kinds of leader (kings, presidents, dictators) are a long-term idea, not now (2026-12-24) |
| Q12 | 2026-12-24 | Realism: should couples have children, with heirs drawn from them? | Yes, ruling families first (2026-12-24) |
| Q13 | 2026-12-24 | May K12, K13 and K14 be fixed, though it changes what existing seeds do and may affect old saves? | Yes, all in one release (2026-12-24) |
| Q14 | 2026-12-24 | Realism: should "Why?" tell the reasons the rules weighed when no event is behind them? 61% of wars cite none | Yes (2026-12-24) |
| Q15 | 2026-12-24 | Realism: should worlds begin with some techniques, faiths and realms? | Yes (2026-12-24) |
| Q16 | 2026-12-24 | Realism: raids: told as a share of the town, rarer inside strong realms, or bands with homes? | Deaths as a share of the town, and rarer inside strong realms (2026-12-24) |
| Q17 | 2026-12-24 | After the realism release, goals won with nobody playing (100 worlds): flame 43, dark age 44, peace 17, unite 31, city 10, dynasty 34, feed 33. Peace was about 30 and One land about 7 before. Rebalance? | |
| Q18 | 2026-12-24 | Copper and tin jump about twentyfold when a town learns bronze and stay there. Should a newly wanted good's price rise over some years, or tin be less scarce? | |
| Q19 | 2026-12-24 | Reigns average about 23 years (14.5 in history). Add abdication or risks of office? | |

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
| K8 | 2026-12-24 | 3 | Fixed 2026-12-26 (it starts as "if famine, then good years"): a new standing order starts as "if famine, then drought" | Fate levers |
| K9 | 2026-12-24 | 3 | Fixed 2026-12-25 (DESIGN 6.42): time ran on behind the win or lose banner | any goal |
| K10 | 2026-12-24 | 3 | The Trade view marks every trading link as dangerous (cause not checked) | seed 7 |
| K11 | 2026-12-24 | 3 | Fixed 2026-12-26 (the map's star; "since before memory"): Faiths legend: a dot for a star; Trade: "market town since year -54" | Faiths, Trade |
| K12-K16 | 2026-12-24 | | Fixed in the realism release (DESIGN 6.41): vanishing temples, false shortages, remarriage, wrong endings, two ages and circular reasons | |
| K17 | 2026-12-24 | 3 | Realism, smaller: towns too alike in size, tin and copper prices stuck at the ceiling, famines nearly always two seasons (R8, R9 in the realism report) | reports/2026-12-24-realism.md |

## Decided

| Date | Decision |
|---|---|
| 2026-12-25 | One land is won by holding 30% of towns for 10 years in a row as the largest realm (new games); time stops at an ending |
| 2026-12-24 | QA does not run after every commit or push: ask the owner each time whether to run it |
| 2026-12-24 | Atlas is the default skin; the looks and the music of all three skins are approved as they are |
