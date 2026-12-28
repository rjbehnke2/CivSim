# CivSim (working title): Design and Progress

**Last updated:** 2026-12-19
**Current phase:** Phase 1, simulation core (M1, M1.5, M2a, M2b complete; M3 next)

This is the running document. Update the status snapshot, decisions log, open questions, and changelog at the end of each working session.

---

## 1. Vision

A human civilization simulator where the player is a **storyteller, not a micromanager**. The player adjusts environment variables and nudges conditions, then watches the rise and fall of empires, technologies, religions, and cultures play out from the bottom up.

- **Borrowed from RimWorld (mechanics only, not a clone):** individual contribution to the group, rich personality and traits, needs and mood, a storyteller-style intervention model.
- **Different from RimWorld:** no control of individual characters, building, or tasks. Scale is centuries and millions of people, not one colony.
- **Closest precedents:** Dwarf Fortress (Legends mode), Crusader Kings (traits drive history), Songs of Syx, Dominions. The open territory is the combination: RimWorld-depth individuals at civilization scale with an indirect-control player.

**What makes it work or fail:** emergent history that is *believable* (not noise, not the same outcome every time) and *legible* (the player can see why things happened).

---

## 2. Status snapshot

| Area | Status | Notes |
|---|---|---|
| Concept and scope | Done | Section 1 |
| Character and cohort data model | **Implemented** | Characters and cohorts hold ideas (M6); roles (M7-M11); needs, mood, wealth, grudges, ambitions and relationships (M12) |
| Character AI | **Implemented and tested (first pass)** | M12: needs and mood, grudges, ambitions, 20 utility-scored actions under a yearly budget that press on the other systems, lazy relationships (friends, rivals, marriage, feuds, patrons), life arcs in biographies (section 6.23) |
| Promotion sampling | **Implemented and tested** | Milestone 1 |
| Demotion | **Implemented and tested** | M3: leaders fade back into their cohort with their current values (Q-D1, Q-D2) |
| Character lifecycle | **Implemented and tested (first pass)** | M3: aging, death, standing, movements, suppression, lazy heirs and houses. Section 4.8 |
| Cohort splitting and merging | **Implemented and tested (first pass)** | M4: several cohorts per band (groups); movement factions (event-driven) and a statistical 2-means safety net; merging with hysteresis. Section 4.6 |
| Formative history (backstories) | **Implemented and tested** | M2a. Event content is placeholder; the M2b loop records famines, plagues and raids |
| Seasonal simulation loop | **Implemented and tested (first pass)** | M2b: demography, placeholder food + safety needs, grievance, riots, rebel leaders. M5 adds production by occupation and the flows between settlements. Section 4.8 |
| Economy / resources / settlements | **Implemented and tested (first pass)** | M5: a map of sites and links (abstract graph), farmers, artisans and soldiers, goods as tools and wealth, trade, migration, founding and abandonment, spreading unrest. Sections 4.7, 4.9. M11: commodities from deposits, markets, merchants and merchant houses, market towns, roads, caravans, bandits, seasons, tolls, monopolies, pacts, embargoes, shortages and wars over trade (section 6.22) |
| Ideas system (religion, tech, culture) | **Implemented and tested (first pass)** | M8 adds technology: 14 authored techniques invented from need, resources, literacy and contact, spread along links, lost by shrinking towns; soil wear (section 6.19). M7 adds religion: temples, priests, prophets, holy sites, rivalry (section 6.17). M6: beliefs and customs held as shares per cohort; founded by notables, spread by contact, trade, migration and movements; schisms, local variants and blends. Section 6.14. Religion and technology build on it |
| Polities and conflict | **Implemented and tested (first pass)** | M9: chiefdoms, councils and theocracies formed by colonies, strong notables, union and secession; rulers and houses; taxes, granaries, order, aid, laws and legitimacy (section 6.20). M10: wars fought in seasonal campaigns, conquest, sack, absorption, tribute, levies, generals and weariness (section 6.21) |
| Chronicle (causal event log) | **Implemented; storytelling first pass** | Every event cites its causes; `Core/Story` names people and places and tells why-chains, biographies and timelines (section 6.18) |
| Player agency | **Implemented and tested (second pass)** | M13: the player as an unseen force with 16 levers (climate and weather, disease, resources and land, nudging people), influence with subtlety pricing, a forecast before acting, consequence reports and Why? back to the player's hand, an optional storyteller (Calm, Drama, Chaos) and seven scored scenarios (section 6.24). M14: 7 more levers on realms and fate (a ruler's death, a mutiny, a border incident, an omen, a prophecy, a curse, standing orders), a bot playtester and tuning from it (section 6.25). M15: forecasts checked against twin worlds (section 6.26) |
| Saves and data | **Implemented and tested** | M14: saves as replays with a hash check, rewinding and branching, JSON data packs for every definition table, partial packs for mods (section 6.25). M16: snapshots make loads and rewinds fast; packs can add techniques, traits and commodities (section 6.27) |
| Notable budget | **Implemented and tested** | M13: a living budget that scales with the world, yearly and per-town promotion caps with priorities by role, a hard cap (section 6.24) |
| Unity project | **Created; Core compiles and runs in Unity** | M1.5. Unity 6000.7.1f1, URP 3D template, editor smoke test only |
| Unity viewer / UI | **Ninth pass** | Map with faith, temple, holy-site, rivalry, technology, soil, polity, war, trade, resource, people and intervention layers (reach rings, closed passes); a Player tab (influence, lever palette, plan editor with cost, check, reach and forecast, interventions and their consequences, storyteller, scenarios) and a "your hand" view of the chronicle and Why?; settlement, temple, technology, polity, war, trade, character (mind and relationships), people, chronicle, Why?, timeline, faiths, technology, polities, wars, trade and history-chart panels (UI Toolkit). 286 viewer checks. M14: Save, Load and Rewind, realm and house targets, Realms and Fate groups. M15: conditions, omens, standing orders' follow-ups, fate state, a data-pack picker; 319 viewer checks. Sections 6.16, 6.18, 6.25, 6.26 |
| Playable game (Kleio) | **First playable** | M19: the game is named Kleio. A Mac app (Mono, universal, 122 MB) with a start screen, scenario cards with difficulty, a pause menu, a win/lose banner, autosave and an in-game "How to play" guide; a self-test inside the built app (section 6.30) |
| Headless batch runner (`Sim.Cli`) | **Implemented** | M2b: `run`, `batch` (distributions across seeds), `people` (biographies with causal chains); `analyze` (balance report, section 6.8). M14: `--save`, `load`, `rewind`, `data export`/`check`, `--data`, `play` (the bot playtester) |

---

## 3. Decisions log

| # | Decision | Rationale |
|---|---|---|
| D1 | Hybrid fidelity: **Characters** (individually simulated) plus **Cohorts** (statistical groups) | A civilization has millions of people; cost scales with cohort count, not population |
| D2 | Time step is **one season** (4 per year); player can fast-forward | Keeps centuries tractable; no real-time tick simulation |
| D3 | Personality uses **both** continuous axes and discrete traits | Axes aggregate cleanly into cohorts; traits give characters recognizable identity |
| D4 | Cohorts **start coarse and split only when divergence demands it** | Preserves the performance win; avoids cohort explosion |
| D5 | Engine: **Unity** (C#) | User knows C#; Unity Personal is free under $200K revenue/funding (verify current terms before shipping) |
| D6 | Simulation core is an **engine-independent library**; Unity is a viewer | Enables headless tuning runs, engine portability, and fast tests |
| D7 | Core targets **netstandard2.1, C# 9** | Safe subset for Unity 6 |
| D8 | Core uses its own **PCG32 RNG**, `double` everywhere, no order-dependent iteration over `Dictionary`/`HashSet` | Deterministic, replayable history across platforms |
| D9 | **No DOTS/ECS** for now | Seasonal steps plus cohort aggregation make plain classes fast enough |
| D10 | UI: **UI Toolkit** (planned) | Better fit for data-heavy panels than uGUI |
| D11 | Save format: Newtonsoft JSON while prototyping; consider MessagePack/MemoryPack later | Readable now, compact later |
| D12 | Mechanics borrowed from RimWorld are fine; **implementation and content are original** | Mechanics are not copyrightable |
| D13 | Formative nudges are **mean-zero redistribution**: marked +n(1−p), unmarked −n·p, Gaussian part drawn from R − D | Cohort stats already include what the cohort lived through; nudging on top would double count. Keeps "neutral = random cohort member" exact; history changes *who* is selected |
| D14 | Characters carry a **structured backstory** (`FormativeExperience`: event id, type, season, age, severity, exposure, other party, applied shifts); grievance is a later reading of it | No grievance/mood/polity system yet (Q-D4); event ids give the chronicle its causal links |
| D15 | Biography relevance is **profile alignment** (how much an event's nudge raises the trigger profile's score), not a trigger-kind table | No extra taxonomy to maintain; works for any profile |
| D16 | M2b needs are **food + safety** only, both placeholders: a yearly harvest per settlement, and raids by abstract raider bands | Gives famines, raids and grievance to drive the loop before Q-D4 and the M5 economy. Raids get their own formative kind, so "conquest" stays for real polities |
| D17 | **Riots promote rebel leaders** in M2b; characters don't age or die until M3; a notable budget (2,000) caps them | Exercises formative history in real runs; keeps the character count bounded |
| D18 | **Independent settlements** in M2b (no graph, migration or trade) | Basic loop is easy to tune and read first; the graph waits for M5 (Q2) |
| D19 | Core.Tests and Sim.Cli target **.NET 10 LTS** (SDK in `~/.dotnet`); Core stays netstandard2.1 | net8.0 couldn't run here; 10 is the current LTS |
| D20 | A settlement's cohorts **share one event history** (256 events) | The formative window is age-based, so each person only sees events from their own youth; aging needs no history copying |
| D21 | **Preventive check** on fertility (falls as the smoothed harvest-to-need ratio drops from 1.35 to 1.0) | Without it population sits at the food limit and every bad harvest is a famine (first run: 23 famines per settlement per century) |
| D22 | Worlds start at equilibrium plus a **60-year burn-in** ("prehistory") before year 0 | Without it the first ~15-45 years were a transient (seed 42: 49 famines in years 0-14 vs ~14 afterwards). The burn-in also gives the founding generation a real formative history. Prehistory events stay in the chronicle with negative seasons; nobody is promoted before year 0 |
| D23 | **Half of climate variance is world-wide** (one shared AR(1) state mixed with each settlement's own) | With independent weather, 50 settlements averaged out and every world ended at 0.97-1.03× its start. Shared bad years give worlds good and bad eras: 48% of famines now fall in years when ≥10% of settlements starve together |
| D24 | **Heavy-tailed plague** (Pareto severity, index 1.6, capped at 1) plus rare **pandemics** (world event, ~1 per 240 years per world, reaching ~75% of settlements within a year) | Before, the worst plague in 9,000 world-years killed 17% of one settlement. History has rare catastrophes; now a pandemic kills ~21% of a world (max ~34%) and local outbreaks reach 50%+ at p99. Outbreaks cite the pandemic as their cause |
| D25 | **Pre-modern demography**: life expectancy at birth ~31, about 54% reach age 10, crude birth and death rates ~35 per 1,000; preventive check retuned to 1.0-1.45 (floor 0.2) to keep famine rates where they were | The first pass (life expectancy 44, rates ~25) looked like a well-off early-modern village. Rough reference ranges for agrarian societies: life expectancy 25-35, rates 35-45 |
| D26 | **Rebel selection temperature 1.2** (was 0.6) | At 0.6, 91% of rebel leaders were Defiant and 98% more aggressive than their cohort, against guardrail 4.10. Now 54% Defiant, 10% less aggressive than their cohort, median aggression z 1.3 |
| D27 | **Leaders lead movements and can be suppressed** (Q-D11) | A leader's *standing* (0-1) grows with adult grievance and with riots led, and decays when things are quiet. The strongest active leader lowers the riot threshold and raises the riot chance, and leads the next riot instead of a new person rising. After each riot the authorities may suppress the leader: execution (a martyr, raising grievance) or prison for 3-12 years. Abstract authority for now; polities replace it later |
| D28 | **Demotion when standing stays below 0.15 for 5 years**, or death (Q-D2). The notable budget counts *living* notables | Leaders whose cause is alive stay notable; faded ones free their place. Median time as a notable is 15 years |
| D29 | **Demotion folds in current values** (Q-D1) | Cohort statistics stay exactly consistent with the people in them; the character record stays, marked Returned |
| D30 | **Lazy heirs** (Q-D8): an ended leader leaves a *house* in their settlement for 100 years; a new leader there is an heir with probability 0.35, pulled toward the house's last member: z = 0.4 z_ancestor + sqrt(1 − 0.4²) z_drawn | Dynasties without family trees. Heirs of heirs keep the house id, so houses can span generations. Explicit children wait for relationships |
| D31 | **Several cohorts per age band**: `CohortKey` gains a `Group` (0 = the main cohort, always first in its band); a group's members age into the same group in the next band | Splits need somewhere to live; keeping the main cohort first keeps worlds without groups bit-identical (M1, M2a hashes unchanged) |
| D32 | **Splits carve estimated sub-groups out exactly**: draft virtual people with the promotion code, estimate the sub-group's moments, pull them toward the parent per dimension only as far as needed for the rest to keep ≥ 25% of its variance, then subtract the statistics | Conserves people, sums, traits and grievance mass exactly while using the same sampler as promotion (D4). A whole-slice guard flattened splits whenever one noisy dimension failed, hence per dimension |
| D33 | **Movement factions** (the first event-driven split): a leader at standing ≥ 0.55 founds a faction from 6% of each adult band, tilted toward a follower profile (aggressive, impatient) with grievance raised; it recruits 2% a year while the leader is strong, loses members as the leader weakens, goes leaderless when the leader dies or fades, and can be taken over by the settlement's next leader. Members count double in riot grievance and stay angry longer | Uses M3's movements; no ideas, migration or conquest exist yet to drive splits |
| D34 | **Statistical split on excess spread** (Q-D9): every 10 years, a cohort of ≥ 1,000 whose axis std exceeds 1.5× baseline splits by 2-means on 200 drafts, standardized by the *baseline* std; halves need ≥ 500 people; at most 4 cohorts per band | Cohorts store only means and variances, so excess spread is the only visible sign of mixing. Standardizing by the cohort's own std hid the very axis that triggered the split |
| D35 | **Merging and hysteresis**: non-main cohorts under 50 people merge into the main cohort; factions under 100 dissolve; split groups re-merge when their axis means are within 0.25 pooled std. A 2-means half of an over-spread axis is ~2.7 std from the other and well under the split ratio, so splits don't thrash | Q-D9's values, chosen by experiment; revisit when beliefs and migration mix populations |
| D36 | **Riots always say why**: a riot cites famines, plagues, raids and suppressions in the 2-year window; if there are none, the latest within 4 years (grievance lingers, longer in factions); and an established leader's riot also cites their previous riot | After M3-M4, 7-8% of riots cited nothing: they came 2-3.5 years after the last shock, or from a leader's agitation. Chronicle only, so the simulation and hashes are unchanged |
| D37 | **The world is an abstract graph of sites** (Q2): 1.5 sites per starting settlement, scattered with a minimum spacing on a square of one site per unit area, each linked to its 3 nearest neighbours plus a spanning tree (always connected). Sites have log-normal *fertility* (land, std 0.25) and *materials* (craft resources, std 0.5), smoothed once over the links so regions form. The starting settlements take the best land, with some luck; the rest are empty | Cheap, deterministic, and enough for distance, chokepoints and isolation. A viewer can draw it as a map. A grid can come later if borders need it |
| D38 | **Occupations are cohorts**: farmers (the main cohort of each band, still first), artisans and soldiers, keyed by `CohortKey.Occupation`. Children all farm; groups (factions, splits) are farmers. People who change jobs are carved out by an exponential tilt (`Splitter.TakeShifted`: the mover's primary-skill mean sits 0.5 std above the cohort's), and artisans and soldiers learn their trade faster as they age | Selection and learning make artisans better craftsmen and soldiers better fighters than farmers of their age, with exact conservation. The analytic tilt needs no drafts, so job changes stay cheap |
| D39 | **Effective labor is linear in individuals**: sum over people of labor share × (0.4 + 0.1 × primary skill). Notables work by their own skill, less 0.5 × standing of their time; prisoners don't work | Promotion moves a person's output from the cohort to the character exactly, so the economy can't jump (DESIGN 4.9; the output-equivalence test checks it to 1e-12). Land saturation applies to the settlement's total, after the sum |
| D40 | **Goods are tools and wealth**: artisans make goods (× site materials); goods decay 10% a year, raise farm output by up to 35% (`ToolBonus` × gpc / (gpc + 1)), lure raiders a little and are looted. A local price (value × food abundance × (1 / gpc)^0.5) sets artisans' income; the settlement's target artisan share moves with income relative to farming, and every band closes 30% of its gap to it each year | Jobs follow need and reward, and settlements specialize by terrain (artisan share vs materials, correlation 0.90). A target that tracked the current share ratcheted down, because children start on the farm and bands always lag, so the target is a state of its own |
| D41 | **Soldiers follow raid pressure**: target share 2% + 0.4 × smoothed yearly raid severity (at most 12%); defense = militia (everyone's combat skill) + 4 × soldiers' share of effective labor, capped at 0.6. Old soldiers retire to the farm | The safety need now shapes the job mix; a settlement that keeps getting raided arms itself and feeds the soldiers |
| D42 | **Trade along links**, every season, in a fixed edge order: food flows from fuller to emptier granaries (paid in goods when the buyer has them, partly a gift otherwise; the giver keeps half a year), and goods flow from cheap to dear markets, paid in food. A share exp(−distance) of the flow gets through, and 5% per unit distance is lost | Neighbours soften each other's famines, and craft towns eat by selling goods. About 7% of the harvest moves between settlements |
| D43 | **Migration** each spring toward more attractive neighbours (food, safety, low grievance, room), up to 3% of a settlement a year, mostly young adults and children; only farmers move, tilted curious and ambitious, and they bring their food. Moves of 300+ people enter the chronicle, citing the push (famine, raid, riot) | People vote with their feet; migration mixes populations, the first real input for the statistical split (still idle: cultures differ by only 0.3 std) |
| D44 | **Founding and abandonment**: each spring a crowded settlement (at least 8,000 people, smoothed harvest/need < 1.05) founds a new one on an empty linked site with probability 0.02, sending 8% of its people with a year's food. A settlement below 300 people is abandoned to its most attractive neighbour, notables included | Worlds grow onto free land (about 11 foundings per world in 300 years, population ×1.18 median) and could shrink. Abandonment is a safety valve that normal runs don't reach |
| D45 | **Unrest spreads**: a riot raises linked settlements' adult grievance by 0.1 × access × severity and becomes a citable cause there; a movement whose leader is at standing ≥ 0.55 opens *branches* in linked settlements (chance 0.25 × access a year, half the founding share), led from home | Movements now have reach (Q-D13): ~4 branches per world, 14% of riots cite a neighbour's riot |
| D46 | **Riot threshold 0.45 → 0.40** | Trade and migration softened hunger and riots fell to 0.42 per settlement per century; 0.40 restores ~0.70 |
| D47 | **People don't sell their granary reserve for goods**: food paid for goods comes only from stores above 1 year of need (food relief still keeps 0.5). Preventive check retuned to 0.97-1.42 to keep the famine rate | Over 1,000 years, farming towns poor in materials sold their stores down to half a year for tools and starved constantly (67 famines vs 0 in craft towns; famine dispersion 36). With the reserve, famine-prone places are the harsh-climate ones again (dispersion 4.0 over 300 years, 3.8 before M5) |
| D48 | **Ideas are counts of holders per cohort** (`IdeaSet`): beliefs exclusive (at most one per person), customs independent. Every population operation moves them exactly, like trait counts; a split keeps both sides consistent (no side holds more of an idea, or more beliefs, than it has people) | Gradual adoption, exact under aging, deaths, migration, jobs and group splits, and cheap (a few entries per cohort). Answers Q-D5 for cohorts |
| D49 | **Notables found ideas**: an active notable founds one idea in a lifetime, more likely if curious or Visionary. Zealots, the orthodox and believers found beliefs (a believer's is a schism of their faith); others found customs. The idea's effects mirror the founder's personality relative to their cohort; appeal is luck (log-normal) | Ties ideas to characters and the chronicle: every founded idea has a founder, a settlement and a cause |
| D50 | **Spread**: contact with local holders and exposure from linked settlements (0.01 × access, more along busy trade routes); receptivity rises with curiosity, falls with orthodoxy, rises with grievance; holders drop ideas at 8% a year; switching faith is harder against orthodox beliefs; movements spread their leader's ideas 3× faster; children take their parents' ideas. An idea reaching a settlement for the first time arrives as a local variant 5% of the time (variants don't vary further); two beliefs each held by a quarter of a settlement blend at 0.5% a year | Contact 0.05 let one faith take most of the world; 0.01 leaves 1-3 majority faiths per world. Unlimited variants cascaded (1,800 ideas in 100 years) |
| D51 | **Effects**: a settlement's ideas shift riot temperament (aggression − patience, at half weight), speed the fading of grievance (patient creeds only: *never* slower) and raise food gifts (empathy). Customs past a total share of 1 average rather than stack | Founders are mostly rebels, so ideas lean impatient and aggressive; a two-sided consolation effect raised riots from 0.70 to 0.86. One-sided: 0.71. Stacked customs reached +7 aggression |
| D52 | **A religion is a belief with institutions**: a belief holding a majority of a settlement founds a temple there (5% a year); it closes when the faith falls below 15%. Temple authority grows toward the faith's share (10% a year). The faith's birthplace becomes its holy site | Religions persist through institutions, not only through belief shares; temples make the difference between a widespread belief and an established faith |
| D53 | **New routes to notability**: high priests (promoted from the faithful with an orthodox, kind, patient profile; standing = their temple's authority; succession when they die) and prophets (raised within a year by a famine or plague of severity >= 0.3, chance 0.15 × severity; they found a belief at once, citing the crisis). Only rebels lead riots, movements and houses | Answers part of Q-D16: ideas no longer come only from riot leaders. About 21 prophets per world in 300 years; 9 of their faiths reach 1,000+ people |
| D54 | **What temples do**: a tithe of food (3% × share of a year's need, only from stores above one year) that is given back in hunger (half the shortfall, more for kind faiths); order (riot threshold +0.03 × authority; suppression 1 + 0.5 × authority times as likely); persecution of other believers (grievance +0.05 × authority × (0.5 + orthodoxy) × their share, per season); pilgrims' offerings to the holy site (1% × access × share of goods a year) and faster spread along its links (3×); rivalry between linked settlements with temples of different faiths (raid chance × 1 + 0.5 × rivalry, riot contagion ×2) | Order 0.05 with persecution 0.03 cut riots by 15%; 0.03 and 0.05 keep the riot rate (0.74 vs 0.71) while moving unrest from orderly single-faith towns to mixed ones |
| D55 | **Crises test or deepen faith, by temperament**: for 3 years after a famine or plague, beliefs with an orthodoxy effect above 0.3 are dropped half as often and the rest twice as often; people are 1.5× as receptive, or half as receptive under an orthodox majority | The user's choice: "both, by temperament". Disasters drive conversions and new prophets in open faiths, and entrench orthodox ones |
| D56 | **Technology: an authored list, emergent timing** (the user's choice). 14 technologies in 6 domains (farming, storage, craft, war, health, knowledge), tiers 1-3, with prerequisites (crop rotation needs the plough; bronze needs pottery; iron and bronze arms need bronze; sanitation needs medicine; the calendar and mathematics need writing). Effects are multipliers: harvest, goods made, spoilage, plague deaths, invention, soil wear, and added raid defense | Hand-written names and effects keep stories legible ("Beldun invented pottery"); when and where they appear is left to conditions |
| D57 | **Invention drivers** (all four of the user's): per settlement and technology a year, 0.0002 × 0.4^(tier-1) × need × resource × curiosity and scholarship × size^0.5 × (1 + trade) × knowledge techs. Need is 0.5 + 1.5 × a decaying memory (×0.8 a year) of famines, raids or plagues by severity; resource is fertility or materials. Inventions cite the worst recent hardship of the matching kind | 0.002 gave every settlement every technology within 100 years; 0.0002 gives about 2 known per settlement after a century, 5 after two, 8 after three, and the full list by year 500-600 |
| D58 | **Diffusion along links, and loss**: a technology passes along a link with chance 0.05 × access × (1 + trade) a year, at most one per link and direction; settlers take their home's knowledge. A settlement below 10% / 30% / 50% of the starting settlement size (by tier) for 20 years, or a craft technology with under 3% of labor in crafts, forgets it unless a known technology depends on it (chronicled as a lost technique) | The user's choice "along links, can be lost". 10 years of shortfall lost twice as many techniques as were invented |
| D59 | **Land degrades** (the user's choice "tech raises capacity, land degrades"): soil quality falls when farm labor (with tools, against the original land) works more than 88% of its potential, by 10% of the excess a year times the techniques' wear (irrigation 1.5×, the plough 1.3×, crop rotation 0.4×); under that it recovers by 10% of the slack. Quality floors at 0.5; land = original land × quality | Without technology the median settlement uses 86% of its potential, so 88% means little wear before technology. Measuring against current land ran away to the floor |
| D60 | **Birth check lowered to 0.96-1.41** (from 0.97-1.42) | Technology cut famines to 1.0 per settlement-century over 600 years, a world of plenty with little pressure; 0.96 brings famines back to 1.61 (M7: 1.45) while population grows 1.41× in 300 years (M7: 1.23×) |
| D61 | **Polities form four ways** (all of the user's): a colony joins its parent's polity, and an independent parent and colony form a council; a rebel at standing 0.45 (chance 0.1 × standing a year) or a high priest at temple authority 0.8 (0.02 × authority) founds one in an independent settlement; independent settlements join a linked polity (chance access × legitimacy × (0.01 × (1 + shared faith + trade + raid memory) + 0.04 × the ruler's standing)); angry members secede (grievance above 0.3, chance 0.3 × excess × (1 − legitimacy)), and a strong rebel there founds a new chiefdom | Rebels rarely pass 0.6 standing (p99 0.56-0.62), so 0.7 gave almost no chiefdoms and let theocracies dominate; 0.45 with a stricter bar for priests gives about 4 chiefdoms, 9 councils and 5 theocracies per world at year 300 |
| D62 | **Government by type** (the user's choice "mixed"): chiefdoms have a ruler (a new `Ruler` role) and a ruling house; succession goes to an heir with the house's personality, unless disputed (chance 0.4 × (1 − legitimacy): a new house, legitimacy −0.15). A crowned rebel's own house becomes the dynasty. Theocracies are led by the capital's high priest and fall to a council if the temple closes. Councils have no ruler and dissolve when down to one settlement. A strong rebel in a capital with legitimacy below 0.4 may seize power (a coup: the old ruler is killed) | Uses the houses and standing already in the loop; rulers' standing is legitimacy and they don't fade or lead riots |
| D63 | **Powers** (all four): taxes each spring (5% of goods, the capital half; 30% of that to the capital's court, the rest to a treasury that decays 10% a year; 5% of food above a year's need to a granary holding up to 0.3 years of need); relief of 30% of a member's shortfall from the granary; order (riot threshold + 0.03 × legitimacy) and suppression (× 1 + 0.5 × legitimacy; executions cost 0.02 legitimacy); defense aid (10% of other members' soldiers, if the treasury can pay); taxes add grievance (0.003 a season, half in the capital) | Relief of 50% cut famines by 14% on the same worlds; 30% with a heavier tax burden leaves famines at 1.55 (M8 1.61) and riots at 0.69 (0.70) |
| D64 | **Laws** (at most one change a year, each holding at least 20 years): the state granary after famines (members' mean famine memory above 0.6: double food tax, relief 50%), conscription under raids (mean raid memory above 0.6: defense +0.05, grievance +0.003 a season; repealed below 0.1), and an official faith (the ruler's religion, or a council capital's majority religion, once it has a temple in the capital: spreads from the capital to every member, and its temples persecute 1.5× as hard) | Without a minimum term, laws flipped about 200 times per world; with it, about 70 changes per world |
| D65 | **Legitimacy** (all four sources) moves a fifth of the way each year toward 0.45 + performance (prosperity ±0.15, famine −0.3 × share starving, raids −0.1) + faith (±0.1 for the share holding the polity's faith, +0.05 × the capital temple's authority) + lineage and time (up to +0.1 for a century of the polity, up to +0.1 for 50 years of the house) + fairness (−0.05 for taxes, −0.4 × members' grievance, −0.05 under conscription) | Mean legitimacy settles near 0.47-0.49, low enough that secessions (about 20 per world in 300 years) and the occasional coup happen |
| D66 | **Conquest waits for its milestone**: polities don't fight, merge or absorb other polities; joining is only by independent settlements | Keeps M9 about where states come from and how they hold together; leaves many small polities (about 18 standing, 3 members on average, the largest 14) |
| D67 | **Wars start for four reasons** (all of the user's): each spring a polity at peace may declare war on a neighbouring polity, with chance 0.01 × temperament × (2 × its share of the pair's strength)^3 × (1 + scarcity + faith + enmity). Temperament: a chief's ambition and aggression (theocracies 0.7, councils 0.5, half without a ruler). Scarcity: low prosperity and famine memory. Faith: rival religions and rivalry on the border. Enmity: past defeats and lost settlements, fading 5% a year. One war at a time per polity; a 15-year truce follows | About 25 wars per world in 300 years: 15 from ambition, 8 from faith, 1 from hunger, 0.5 for revenge |
| D68 | **Seasonal campaigns** (the user's choice): each season the attacker campaigns against the richest defender settlement on the border; a battle is fought with chance 0.5 and won with probability Sa^1.5 / (Sa^1.5 + Sd^1.5). The attacker commits 60% of its strength; the defender has the front's own plus 30% of the rest, +30% behind palisades. Strength = (soldiers + 0.4 × levies) × (1 + 3 × technology defense) × the general's bonus. Losers lose 15% of the men engaged, winners 5%. Battles move a war score | The user weighed seasonal campaigns against single decisive wars and kept seasonal: they give generals battles to rise in, weariness time to build, and levies a real harvest cost |
| D69 | **Outcomes** (all four): with the score at 0.3, a won battle takes the front: it is sacked (40% of food and goods to the winner's capital, 3% of its people killed, 5% flee to the loser's largest neighbour), changes hands, and its people record a conquest in their cohort history (formative for those young) with grievance +0.3. Taking the capital ends the polity (its ruler is killed; each member joins the winner with chance 0.6, else goes its own way). Peace each spring by exhaustion (0.15 × years / 5 × the sides' lack of legitimacy), a decisive score (0.7) or 15 years; a loser with score 0.25 against it pays tribute (20% of treasury and granary, 2% of members' goods a year for 10 years) | Conquest consolidates the map: 7 polities standing at year 300 instead of 18, the largest with 45 settlements |
| D70 | **Armies and costs** (all four): the weaker side levies 10% of its adult farmers (their farm work is lost); generals rise from the soldiers at a war's first battle (a new `General` role, gaining standing with victories, sometimes killed in defeat, fading in peace; a strong general can lead a coup or secession like a rebel); weariness adds grievance (0.003 a season, growing with the war's age) and costs legitimacy each year and with lost battles; bronze, iron and palisades raise strength | Wars kill about 63,000 people per world in 300 years (battles 52,000, sacks 12,000), well below famine and plague; balance moved little (riots 0.66, famines 1.52) |
| D71 | **Commodities from deposits** (the user's "local resources" and "luxuries"): five besides food and goods (salt, copper, tin, iron, fine goods), each found at 7-15% of sites (own RNG stream, so the map is unchanged), worked by artisans (a deposit with a normal craft share yields 5× its town's own need). Salt is wanted everywhere and cuts spoilage by up to 15%; copper and tin only once bronze is known, and bronze and bronze arms work in proportion to the lesser supply (30% even without); iron likewise for iron working; fine goods are wanted with wealth and lend a capital's court legitimacy | Technology now depends on trade: copper supply 0.61 and tin 0.40 where wanted, so bronze works at about 60% on average |
| D72 | **Markets and merchants** (the user's "deeper staples", "merchant cohort", "merchant houses"): each settlement prices each commodity by need against stock (elasticity 0.7, 0.2-5× value); each season commodities move from cheap to dear along open links, paid in goods, and merchants keep 10% of every payment. A fourth occupation, merchants (skill: leadership), follows its income against farmers' like artisans; a link's capacity is 0.6 + 15 × the ends' merchant share (×1.3 at a market town). Rich market towns raise merchant notables (`CharacterRole.Merchant`), often heirs of a remembered merchant house; their standing follows the town's merchant income; a merchant of standing 0.5 in a council's capital leads the council | Merchants are about 2% of labor (p90 7%); about 8 merchant notables live per world. Merchants found no ideas: when they did, 22 merchants tripled the ideas founded |
| D73 | **Market towns** (the user's choice): a settlement whose links carry 3.5× the median settlement's trade (against its consumption, smoothed) with three busy partners becomes a market town, and stops being one below half that bar. Relative to the median because merchants and markets feed each other: a fixed bar gave 54 or 1 market per world with small parameter changes. Market towns draw migrants (+0.1 attractiveness) and raise link capacity | About 10 market towns per world at year 300 (15%), 23 founded and 17 lost in 300 years |
| D74 | **Routes, caravans, bandits and seasons** (all of the user's route answers; built by a parallel core agent, D77): busy links (yearly value 18% of the pair's consumption for 10 years) become named roads that shorten the way by 30% and decay after 10 quiet years; caravans from market towns and merchant towns reach the best market 2-3 links away, carrying commodities, ideas and techniques; bandit danger on each link rises with raids, grievance, poverty, traffic and war, falls with soldiers and patrols inside a polity, takes up to 4% × danger of what passes and sometimes a whole caravan (soldiers escort); trade runs at 1.1 / 1.3 / 1.05 / 0.55 by season and slows in bad years | About 28 roads per world (a quarter of inhabited links), 120 first caravans and 83 banditry events in 300 years; mean loss 0.6% |
| D75 | **Polities and trade** (the user's "polities" and "agreements and embargoes"): a polity whose links carry 30% of its consumption a year adopts tolls (a law; 5% of commodity payments at each side of a border); a polity holding half the settled deposits of a commodity declares a monopoly (20% export duty); neighbours that trade a lot sign pacts (chance 0.03 × border trade × merchants' voice × no enmity or faith feud; no tolls, war declarations halved); hostile ones (enmity, rival faiths, more for theocracies) impose 10-year embargoes that close the border; war closes trade between the sides and ends their accords | About 23 pact events and 9 embargo events per world; 4.6 pacts standing at year 300 |
| D76 | **What trade does** (all of the user's effects): inequality (two-class Gini of merchants' income against everyone else's, plus a merchant notable's fortune) adds grievance to non-merchants; trade is a fifth cause of war (border market towns, deposits the attacker lacks, an embargo against it; cited); a needed commodity whose supply falls from 80% to under 35% is chronicled as a shortage citing why its main supplier stopped (war, embargo, bandits, its own famine or plague), at most once in 20 years per commodity; ideas and techniques travel with merchants (a link's trade, raised by merchants, replaces the old town-wide measure, scaled to match it) and with caravans | Pacts and merchants make wars rarer (28 → 22 per world), and 4-5 of them are over trade; trade softens famines (1.52 → 1.32 in the 60-world check) |
| D78 | **What characters want** (all four of the user's drives): four needs (safety from hardship memories, war and a rival's hatred; wealth against a personal fortune; status against standing; belonging from faith, house, spouse and friends), a mood smoothed toward how well they are met (the least met counts double), grudges remembered from conquest, suppression, raids, kin killed and the formative backstory (at most four, fading 6% a year), and a personal fortune earned from standing, town goods and role | Mean mood +0.23 (p10 −0.20, p90 +0.63); about one grudge per notable, mostly against raider bands |
| D79 | **Ambitions** (the user's "ambitions" and "biographies with arcs"): a notable without a goal takes one up with chance 0.1 a year (more if ambitious), weighted by personality, traits, role, needs and grudges: power, wealth, faith, revenge, glory or protecting their town. Each has a measurable goal (becoming a ruler; tripling a fortune; their faith leading two more towns; the wrongdoer gone or beaten in war; peak standing 0.75; 25 years with the town standing) and may fail or be given up after 20 years. Taking up and every outcome are chronicle events, the outcome citing the taking-up | About 590 taken up per world in 300 years; about 145 achieved and 70 failed or given up |
| D80 | **Utility-based decisions, budget-capped** (the user's "personality-weighted choices" and "budget-capped"): each spring the 12 most restless notables (low mood, an ambition, an ambitious temperament, years since the last decision; at most one decision each two years) score all 20 actions: the action's situational value (`ActionSystem.Evaluate`, 0 when impossible) × fit (1 + personality z-scores × weights + traits + ambition fit + unmet needs + mood bias − risk × caution) + Gaussian noise 0.3, and take the best if it scores 0.5 | About 3,100 decisions per world in 300 years; the mind costs about 6% of run time |
| D81 | **Actions shape the systems** (the user's choice over overriding them): 20 actions in four groups (political, economic, faith, war and violence). Most press on existing systems through fading pressures: a plot lowers the coup bar and raises its chance, and the plotter may lead it; urging war multiplies the declaration rate; a pressed law passes when the next law is due; agitation adds to grievance; preaching adds exposure; zeal multiplies persecution; support adds to legitimacy. A few act directly: marriage, patronage, investment, alms, endowments, hoarding, leading settlers, founding a faith, conversion, raids, assassination, defection | Wars rise from about 21 to 26 per world: the rise is spread over every kind of action. Famines (1.26) and riots (0.63) are unchanged |
| D82 | **Every choice says why** (the user's "visible in the chronicle"): a Decision event names the action, its target and a reason (revenge, ambition, loyalty, fear, want of a need, or temperament) and cites the ambition's or grudge's event; Why? adds a Motive line; biographies of the ambitious are told as rise, goal, struggle, outcome, fate and a one-line verdict | Reasons: ambition 42%, needs 49%, temperament 8%, revenge, loyalty and fear about 1.5% |
| D83 | **Lazy relationships** (all four of the user's relationship answers): ties exist only once two characters meet (same town, the court, opposing generals, the merchants at a road's ends), start from personality, faith and trait fit and competing ambitions, and drift toward that baseline (wrongs fade slower than favours). Friends and rivals with hysteresis; marriage joins two houses as kin; feuds pass to heirs from dead members' hatreds; patrons pay favours or lose clients, who may betray them. At most 12 ties each; only notable pairs reach the chronicle | About 270 Bond events per world in 300 years; relationships cost about 1% of run time |
| D84 | **Parallel core work, second round** (the user's "run this in parallel if you can"): the main session wrote a compiling skeleton (data, pressure fields wired into the existing systems, stub systems, empty tests, a shared conventions file) and three agents owned the relations, actions and story files while a fourth built the viewer; the main session wrote the mind. The merge needed small fixes where tracks met (a parameter name clash, two tests built on stubs) and exposed two old bugs: houses were only forgotten where someone died, and a caravan could reach a neighbour behind a closed border by a longer path | Four agents and the main session in parallel |
| D85 | **The player is an unseen force** (the user's role answers: goals and scenarios, unseen force): interventions are chronicle events (`Intervention`: the lever, "player" or "storyteller", strength, span) that read as natural events in the ordinary chronicle ("A drought settled on Velmor"); only player-facing views (the player voice, consequence reports, "your hand" marks) say whose they were. No one in the world knows of the player. |
| D86 | **Sixteen levers in four groups** (the user's lever answers): climate and weather (drought, good years, harsh winter, flood), disease (start a plague, ease one), resources and land (reveal or exhaust a deposit, enrich or exhaust soil, open or close a pass), nudging people (a vision gives a notable an ambition, a whisper plants a grudge, an inspiration gives an idea or founds a faith, raising someone makes an ordinary person notable). Each acts through hooks the systems already read (the year's climate, an extra death rate, plague mortality, pending outbreaks, deposits, soil, links, the mind's ambitions and grudges), so its effects are the world's own; several interventions on a place combine (climate shifts add, capped), none owns a hook. |
| D87 | **Influence, priced by subtlety** (the user's budget answers; no cooldowns): influence starts at 30, returns 6 a year, holds at most 100; a lever costs BaseCost × (0.5 + strength) × (1 + 1.5 × reach) × years^0.8 × (1 + 1.5 × (1 − subtlety)), so natural-looking levers (weather 0.8-0.9) are cheap and blatant ones (opening a pass, a vision, raising someone 0.3) dear. A refused plan changes nothing and says why. |
| D88 | **The storyteller** (the user's "storyteller mode"): an optional director with its own pool (Calm 5, Drama 6, Chaos 10 a year, at most 60) acting through the same levers at most every 2, 3 or 1 years: Calm eases plagues, brings good years where hunger looms and rests tired soil; Drama whispers between bitter rivals, gives visions to the ambitious and humbles proud realms with drought; Chaos picks at random. Its spending is its own and never counts against the player's score. |
| D89 | **Consequences are traceable** (the user's consequence answers; no "what if I hadn't" twins): a lever's effects cite its event (famines through the climate hook or the recent-lever fallback, plagues through the outbreak's cause, drownings and frost deaths counted to it, a vision's ambition, a raised person's rise, a new faith's founding), so a consequence report walks forward from it (direct and indirect, each event once, deaths once, bounded), Why? walks back to it, and a forecast before acting runs the settlement forward on 48 fixed climate paths with and without the lever (no RNG, no state change; within about 20% of outcomes for droughts, floods and plague). |
| D90 | **Scenarios** (the user's "goals and scenarios"): seven optional goals (keep a faith alive, unite the land, no dark age, a great city, peace, a dynasty, feed them all), each with a deterministic target, a span, a final outcome, and a score of 80 × progress + 20 × progress × thrift (the share of the player's influence left unspent). No scenario is a free run. |
| D91 | **The notable budget** (roadmap item and risk "promotion storms"): the hard cap (2000 living) binds everyone; rulers, generals and a theocracy's high priest pass every other limit; high priests, prophets, merchants and riot leaders must fit a living budget of max(60, 4 per settlement), 16 living per town, max(12, 0.25 per settlement) rises a year world-wide and 5 a town, each role only up to a share of a limit (riot leaders 0.7, merchants 0.8, prophets 0.9, priests 1.0), so riot leaders are refused first. The player's raise passes the quotas but counts toward them. Default worlds are unchanged; a storm world raises 41% fewer riot leaders. |
| D92 | **Parallel work, third round** (the user's "run it in parallel"): the main session wrote the skeleton (intervention data, the player system, hooks in the loop and every promotion site gated, stubs, empty tests, conventions) and the people levers; five agents built the environment levers, scenarios and storyteller, the consequence story, the notable budget and the viewer's ninth pass, each owning its files, merged by copying and re-verified together. |
| D93 | **A save is a replay** (the user's "save/load"): seed, the parameters that differ from the defaults, the data pack, the season, the state hash and the player's log (`PlayerState.Log`: interventions, storyteller changes, scenarios started and stopped, each with its season). Loading builds the world again and re-applies the log at the same seasons before each step; the hash must match or the load is refused. Storyteller interventions and standing orders firing are not logged: replay makes them again. Saves are small and can't drift from the rules, but loading costs as much as playing the years again. |
| D94 | **Rewinding and branching** (Q8): a rewind is the save's log cut at a season and replayed to it; playing on from there branches history, and the old save is untouched. There is no rewinding into the future. The viewer has Save, Load and a "rewind to year" slider; the CLI has `--save`, `load` and `rewind`. |
| D95 | **Definitions in JSON data packs** (the user's "JSON definitions"; Q13 partly answered): axes, skills, traits, the correlation matrix, formative events, people settings, techniques, commodities, actions, levers and scenarios are written as a pack (`data/builtin.json`, `civsim data export`) and can be replaced by one. Ids and counts are fixed in this version (the code finds things by them); names, numbers and texts change. A partial pack (`"base": "builtin"`) names only what it changes. Every problem in a pack is reported at once and nothing is installed. A pack is process-wide: rows are replaced in the static tables until the next pack or `Reset`. The built-in pack gives identical hashes. Rules stay in code. |
| D96 | **Levers on realms** (Q6's open part): a ruler's death (through the ordinary death, so succession and disputes follow), a mutiny (a general killed by their own army in a war), a border incident between neighbours (enmity and war urge; war is never forced, a truce breaks only at strength 0.8 or more) and an omen (legitimacy up or down, an ill omen feeding a coup plot). They use no randomness. A war declared within 5 years of an incident cites it. |
| D97 | **Levers that act later** (Q6's open part): a prophecy (a seer is raised; if what was foretold happens at the place in time, the seer gains standing and the faith gains believers there and next door, else both lose), a curse on a house (lost standing and wealth, deaths, and grudges among the survivors) and a standing order "if this, then that" (when a condition comes about at a place, another lever acts). The seven conditions are famine, plague, war, a ruler's fall, growth, riot and raid. A standing order's follow-up is prepaid and refunded if it lapses or no longer applies; orders can't be nested, and the storyteller never sets one. |
| D98 | **A bot playtester** (`civsim play`): seven strategies (none, random, the three storytellers, greedy and thrifty planners for each scenario) play every scenario from year 60 over many seeds. Twin games with one action left out measure each lever's payoff per 100 influence. Forecasts are compared with what followed, and the storyteller's choices are counted. Proposals are applied in memory with `--tuned`. The strategies use only Check, Preview and Apply, and replaying a game's log reaches the same hash. |
| D99 | **Tuning from the playtest**: influence returns 9 a year (was 6) and each ring of reach costs 0.8 (was 1.5); enriching the soil costs 18 (was 10, it paid three times any other lever). Scenario thresholds come from the measured spread with no player (unite 0.3 of settlements, a city 1.45× its size, no war for peace, 0.7 famines per settlement-century, learning falling 0.0125, a dynasty for 7 generations). The storyteller's rules were adjusted so they fire (Drama 10 a year every 2 years, rivalry 0.5, proud 0.55; Calm soil 0.9, plagues within a season, and a famine in the past year counts as hunger). Keep the flame now picks a faith that doesn't already hold its towns. None of this touches a world without a player. |
| D100 | **Parallel work, fourth round** (the user's "1, 2 and 3 in parallel"): the main session wrote the skeleton (the player log, lever categories and targets, JSON, saves, replay, CLI and viewer hooks) and built saves, rewinding and the viewer's part; three agents built the data packs, the realm and fate levers, and the bot playtester. One hook outside an agent's files (War.cs) was applied at merge, and the playtester's proposals were then adopted (D99). |
| D101 | **Forecasts that track the twins** (the playtester's forecast errors): neighbours are run season by season beside the target (eating, spoiling, harvesting under the lever and trading food either way, paid in goods), so a regional drought drains them too; temple and realm-granary relief are counted; soil levers look 5 years ahead with the land wearing or recovering as TechSystem's model does. A border incident's chance of war uses the whole declaration rate (peace from trade, scarcity, the trade lure, a realm already at war), with `Forecast.ChanceWithout`; an ill omen's coup needs a real leader in the capital; a prophecy's base rates count from a realm's or town's founding. Measured with `civsim play --forecast` against twin worlds, never with fudge factors; the forecast stays pure. |
| D102 | **Parallel work, fifth round** (the user's "viewer and forecast tracks"): two agents, from the M14 commit, each owning its files (the viewer; the forecast code and its tests); no shared skeleton was needed. |
| D103 | **Snapshots in saves** (the user's "snapshots"): a snapshot is the whole world state at a season, written by a reflection codec over every instance field the World reaches (public or private; `[NonSerialized]` caches left out and rebuilt lazily), keeping shared objects, cycles, doubles' bits and even Dictionary and HashSet slot layouts (the state hash enumerates them), deflated, with a type table, a fingerprint of the definition tables and its own hash. Saves (version 2) carry one at their season and, optionally, every K years; loading restores the latest fitting snapshot and replays only the rest of the log; any snapshot that doesn't fit (another build, pack, branch or parameters, damage) is passed over for a full replay, and version-1 saves load as before. A restored world steps to the same hash and snapshots again to the same bytes, under .NET and Mono alike. The viewer keeps one every 20 years while playing. |
| D104 | **Data packs that add entries** (the user's "deeper data packs"; Q13): a pack may add techniques (with the existing effect fields only), traits and commodities of two kinds, staple (like salt) and luxury (like fine goods); metals keep their rules in code. New entries follow the built-ins in the pack's order, with snake_case ids, prerequisites only on earlier entries and neutral defaults for omitted fields. Nothing can be removed (the chronicle and saves refer to entries by index), but a technique can be `"disabled"`. Actions, levers, scenarios, axes, skills and events stay fixed, with an error that says why. Limits: 256 techniques, 64 traits, 31 commodities. The built-in pack's hashes are unchanged. |
| D105 | **Parallel work, sixth round** (the user's "snapshots and deeper data packs in parallel", then a performance track): three agents from the M15 commit, each owning its files; the main session merged, made the viewer handle longer tables and snapshots, and added Mono checks for the codec. |
| D106 | **A speed pass that changes nothing** (the user's "performance and scale"): idea sets as plain arrays with single-pass merges and non-allocating takes, idea spread visiting only the ideas held or met in a town (the skipped terms are exactly +0.0), town beliefs in one pass, single-axis effective traits, reusable scratch for shifted moves, newborns and aging. Draw order and floating-point order are untouched: every hash, including 200 and 400 settlements over 300 and 1,000 years, and the analyze report are byte-identical. Scratch is `[ThreadStatic]`, so snapshots don't see it. `civsim bench` measures and checks hashes. |
| D107 | **Regional scenarios** (the user's "regional losses" and "narrow the goals"): No dark age, Peace in our time and Feed them all now each watch one region, fixed when the scenario starts: the living towns of a realm of at least three (the most learned realm, the largest, or the hungriest over the past 30 years), or, with no such realm, a town and the towns within two links. No dark age is lost when the region's towns between them forget a technique they knew, or when 20% of them have each lost one (an abandoned town counts); Peace counts only the wars of realms holding a region town; Feed counts only the region's famines. The world-wide versions could not be lost (No dark age) or depended on wars far away. |
| D108 | **A dynasty waits for a throne** (the user's "wait for a throne"): with no ruling house, A dynasty starts anyway and waits up to 40 years; the first house to take a throne becomes the target and the generations count from that spring; if none does in time, it is lost. Before, it couldn't be played in about half the worlds. |
| D109 | **Scenario thresholds from the playtester, again** (24 seeds, no player / greedy bot): No dark age 200 years (wins 71% / 54%), Peace 100 years (33% / 29%), Feed 0.5 famines per town-century (25% / 75%); A dynasty unchanged (17% / 42%). |
| D110 | **The playtester's No dark age and Peace planners rebuilt from probes** (`civsim play --diag`): towns lose techniques when artisans leave (they follow the craft premium, so good harvests drive them out); the planner now presses towns short of artisans with tired soil, hard dry years and floods, and stops opening passes (which spread techniques into towns that couldn't keep them). Peace keeps the region realm's likeliest foe busy with border incidents against third realms, and lets a warlike ruler die. Thresholds kept: with these levers the bot's margin is small, and a real fix is a new lever (a truce, teaching a craft). |
| D111 | **Ideas die** (Q-D16 in part; M16's "where scale breaks"): each spring an idea whose holders' share of a settlement plus its pull from outside (neighbours, caravans, preaching, an official faith) is below 0.2% (`IdeaFloorShare`) is dropped from every cohort there and can't be taken up there that year; customs crowd each other out, holders dropping a custom at the drop rate x exp(1.5 x (the cohort's other customs' shares - 1)) (`CustomCrowding`, `CustomRoom`). A faith is never dropped where it has a standing temple, or at its holy site while it has temples; notables keep their ideas, so a faith dies only when no cohort and no notable holds it. The `Idea` stays for ids, the chronicle and saves. Without crowding every custom that spread faster than it was dropped reached about 70% of everyone and never died. Results change: new reference hashes. |
| D112 | **Viewer toward a playable game** (the user's "play the game in some sense soon"): a regional scenario's towns are ringed on the map; after a fast load the years before the snapshot are replayed on a worker and joined in front of the history charts; a player's own packs folder (with a template of the built-ins) stands in for a file dialog; `link.xml` keeps Core from stripping in player builds. |
| D113 | **Kleio, a Mac app** (M19): the game is named Kleio (the Greek spelling of Clio, muse of history; company Kleio, bundle id com.kleio.kleio). `KleioBuild.BuildMac` builds a universal StandaloneOSX player, windowed and resizable at 1600x900, with Mono (the editor has no Mac IL2CPP module; the script switches to IL2CPP when one is installed). Saves and packs live in `~/Library/Application Support/Kleio/Kleio`, in the editor too. `PlayerSelfTest` (`-kleioSelfTest <report>`) checks the built app end to end. macOS only for now (user's choice). |
| D114 | **The game loop** (M19): a launch opens a start screen over a backdrop world (Continue, New game, Load, How to play, Quit). New game offers eight cards: the seven scenarios with a plain goal and a difficulty word from the M18 wins with no player (Gentle 50% or more, Fair 25% or more, Hard), and Free play; a random seed, or one typed in. A game's world runs a 60-year warm-up on a worker (as in the playtest, so the difficulty words describe the same game), trying up to 12 seeds for one where the scenario has a place. Esc opens a pause menu that stops the clock; a won or lost scenario shows a banner and time runs on (user's choice); the game autosaves every 25 years and on leaving. |
| D115 | **A guide inside the game** (M19): "How to play" is an overlay built in code, with eight pages. Its Levers and Scenarios pages are generated from Core's tables (PlayerSystem.Defs, Scenarios.All) and its numbers from SimParams, so it stays right when a pack or a tuning pass changes them; only each lever's "good for" line is written by hand, keyed by LeverKind. A "?" beside the lever choice opens its entry; a first-time tip points to the guide until dismissed. |
| D116 | **Saving must not stall play**: a snapshot is copied from the world on the main thread, between seasons, by writers compiled per type (the same bytes as the reflection path, which stays as the reference and the fallback); deflating it, and an autosave's JSON and file, are a worker's. An autosave comes up to 2 years early or late to share a rewind snapshot's copy. Manual saves and the save on quitting still wait for the file. |
| D117 | **Save slots**: every manual save is a file of its own (new, or replacing one picked); each game has an id, kept in its saves, and one autosave; the autosaves of the 5 games played last are kept, manual saves are never cleared. Leaving a game any way (another load, New world, a data pack) autosaves it first; leaving one untouched since a manual save or its load writes nothing. |
| D118 | **Night sky**: the map fills the window (towns are stars, realms constellations) and everything else floats over it on cards. The ten tabs stay but live in a book that opens on demand; the card on the right shows one town or person at a glance and folds the rest; one search box finds towns, people, realms and faiths; the timeline marks only significant events. Quick levers open the plan aimed at their target, and never act by themselves. |
| D119 | **Sound and motion are scenery**: they read the chronicle and never touch the world or its randomness. Every sound is computed in code at the start (no files, no licences). Interventions never show or sound, so a storyteller's act does not give itself away; only the player's own act does, as it is made. Motion can be turned off. |
| D120 | **Skins are scenery too**: a skin is a palette, a style sheet, and code for the map, timeline, panels and sounds, each in files of its own. It is a preference, not part of a game: never in a save, never read by Core. Only the skin worn has its sounds and pictures in memory. |
| D121 | **Never hold up the screen**: frames wait for the display, 60 a second at most, and nothing that grows with a world's age and can run on a worker runs on the main thread. A stall is logged locally with the seed and season, so a report can be followed up. |
| D77 | **Parallel core work** (the user's choice of "one extra agent" over three): the main session wrote a compiling skeleton (commodity data, event types, settings, route stubs with neutral defaults, empty test files) and gave a core agent sole ownership of `Routes.cs`, `SimParams.Routes.cs` and `RouteTests.cs`; `SimParams` became a partial class for that. A viewer agent built the trade display against the skeleton's API at the same time | No merge conflicts; the agent's requests outside its files (test tweaks, roads in transport loss) were applied at merge |

---

## 4. Design

### 4.1 Core principle

Every person is either a **Character** (full fidelity) or a member of a **Cohort** (statistics). Both forms share the same vocabulary (axes, traits, skills, beliefs), so people can move between them without losing coherence.

### 4.2 Character

```
Character
  id, name, birth_season, death_season?, location
  cohort_origin
  personality: base axes (continuous) + traits (discrete, max ~4) -> effective axes
  skills: level (0-20) + passion (0/1/2)
  health, needs, mood, ambitions, roles, influence, wealth     [designed, not built]
  beliefs: {idea_id -> strength}                                [designed, not built]
  relationships: sparse capped edges (~20-40), created lazily   [designed, not built]
  biography: append-only list feeding the chronicle
  lifecycle (M3): settlement, status (active / imprisoned / returned / dead), standing and peak,
                  riots led, rose/release/end seasons, house id, heir of
```

- Cohort statistics are over **base** axes. Trait modifiers are layered on top to produce **effective** axes (what drives behavior). Keeping these separate keeps demotion math clean.
- Relationships are sparse. Most "relationships" in a civilization are structural (subject of, member of) and live at group level.

### 4.3 Cohort

```
CohortKey = (settlement, age_band, occupation, culture, faith, group)   # group: 0 = main cohort (M4); occupation: 1 farmer, 2 artisan, 3 soldier (M5)
Cohort
  sufficient statistics: per-axis (n, sum, sumsq); per-skill (n, sum, sumsq); per-trait count
  collective state: needs satisfaction, grievance, wealth, literacy, beliefs, loyalty   [designed, not built]
  flows: births, deaths, migration, resource output                                     [designed, not built]
```

- Sufficient statistics make removal (promotion) and re-addition (demotion) exact inverses.
- Cohort size can be millions at no extra cost.

### 4.4 Promotion (implemented)

Goals: **faithful** (neutral = random cohort member), **conditioned** (triggers shift the draw), **coherent** (axes, traits, skills agree), **conservative** (cohort stats update exactly), **deterministic** (same seed, same result).

Pipeline:

1. A **PromotionRequest** carries the cohort, cause event, season, character id, **temperature**, candidate count K (default 32), and a **profile** (axis weights, skill weights, trait tilts, optional axis pin).
2. Seed an RNG from `hash(world_seed, cohort_key, season, cause_event_id)`. Each promotion is independent, so replays never diverge.
3. **Draft K complete candidates** from the cohort's own distributions.
4. **Score** each against the profile (weighted z-scores of effective axes and skills).
5. **Pick** one with softmax(score / temperature). This is an exponential tilt of the base distribution.
6. **Remove** the chosen character's values from the cohort's statistics.

Drafting a candidate:

- **Axes:** correlated Gaussians via Cholesky (`x = L z`), then `base = mean + std * x`.
- **Axis pin (escape hatch):** to force a deep tail, sample the pinned axis from a truncated normal (inverse-CDF) and shift the rest with exact Gaussian conditioning (`x += R[:,a] * (target - x[a])`). No giant candidate pool needed.
- **Traits:** independent Bernoulli per trait in a shuffled order. Probability = `max(cohort freq, floor) × affinity × tilt^(1/T)`, respecting exclusion groups and the trait cap. Affinity is `exp(a·x − ½ aᵀRa)` so its mean is 1 and cohort trait frequencies are preserved.
- **Skills:** Gaussian from cohort mean/std, clamped to [0, 20]; passion odds rise with level.
- **Age:** uniform within the cohort's age band.

Temperature is the single storytelling knob: high means "an ordinary member of the cohort", low means "a near-perfect archetype". Use high temperatures for appointments, low for dramatic triggers. (Pins are hard conditioning and are not scaled by temperature.)

### 4.5 Formative history (implemented, M2a)

Each cohort keeps a ring buffer (`CohortHistory`, 64 events) of notable events (`CohortEvent`: id, type, season, severity 0-1, optional other party such as the conqueror). Event kinds are `FormativeEventDef`s in `WorldDefs`: an exposure fraction plus per-axis nudges (cohort-std units), per-trait odds factors, and per-skill nudges.

While drafting each candidate (so history influences who is selected):

1. **Window:** take the cohort's events from when this candidate was 5 to 25 (by their drawn birth season) and not after the promotion season.
2. **Marks:** each in-window event marks the candidate with probability p = severity × exposure (capped at 0.95). One RNG draw per in-window event.
3. **Mean-zero nudges (D13):** marked candidates shift by +n(1−p), unmarked by −n·p, so the cohort mean is unchanged. The Gaussian part of the axes is drawn from R − D, where D = Σ p(1−p)·nnᵀ, so the **covariance is exactly R** too. Skills do the same per skill. Trait odds factors are normalized jointly with the personality affinity so **trait frequencies are exact** (before the existing caps and clamps). If many events pile up and R − D stops being positive definite, all nudges for that candidate shrink by a common factor.
4. **Scoring** sees the nudged values, so a patience-seeking trigger prefers famine survivors, a rebel trigger prefers the conquered.

For the chosen character:

5. **Backstory (D14):** every marking event becomes a `FormativeExperience` (event id, type, season, age, severity, exposure, other party, the shifts it applied).
6. **Biography:** up to 3 experiences, picked by severity × exp(relevance / temperature), where relevance is profile alignment (D15). They're written chronologically before the "rose from" line, e.g. "Age 9 (season 316): saw their home conquered (by party 7)."

With no in-window events, the draw and RNG stream are bit-identical to M1 (tested).

Placeholder event content: famine (patience+, empathy−, hoarder ×2.5, farming+), plague (orthodoxy+, zealot ×1.8), conquest (aggression+, defiant ×2, combat+, has other party), migration (curiosity+, orthodoxy−, visionary ×1.5), harsh tax (ambition+, defiant ×1.6, hoarder ×1.4, has other party).

Since M2b the seasonal loop records famines, plagues and raids (a sixth kind, `raid`: aggression+, patience−, brave/craven ×1.4, combat+, the raider band as other party). A settlement's cohorts share one history (D20), so aging between bands needs no copying. Splits (M4) must still carry history along. "Grievance toward the conqueror" exists only as backstory data until Q-D4 is settled.

### 4.6 Cohort splitting and merging (implemented, M4)

- **Structure:** a settlement's band holds a list of cohorts; the first is the main cohort (group 0), the others belong to *groups* (`World.Groups`: factions and statistical splits). A group spans bands: its members age into the same group's cohort in the next band. All loop flows (deaths, births, aging, grievance, labor, riots) run over every cohort.
- **Splitting primitive** (`Splitter`): draft virtual people with the promotion sampler, estimate the sub-group's moments (weighted for a tilt, clustered for 2-means), guard per dimension so the rest stays valid, and carve the sub-group out exactly (`Cohort.Carve`). Grievance mass is conserved.
- **Event-driven splits:** movement factions (D33). Later: founding an idea splits off followers, leading a migration splits off migrants, conquest or secession splits by loyalty.
- **Statistical splits** (safety net, D34): excess spread on an axis triggers 2-means on drafts standardized by the baseline spread. With today's dynamics this never fires (populations don't mix); it is there for beliefs and migration.
- **Merging** (D35): small cohorts merge into the main cohort, factions below their minimum dissolve, split groups re-merge when close. Hysteresis comes from the gap between the split and merge criteria.

### 4.7 Supporting entities (Site and Settlement implemented, M5; the rest sketched)

```
Site         position, links (distance), land (fertility), materials, climate volatility, settlement or empty
Settlement   site, land, materials, food stores, goods, jobs (artisan target, raid pressure), climate state,
             cohorts by band x occupation x group, notables, groups, houses, recent events
Polity       ruler, capital, laws, institutions, treasury, legitimacy, relations
Idea         kind (belief|tech|custom|ideology), prerequisites, effects, mutation rate,
             origin character, parent_idea_id   <- schisms and syncretism
Event        season, type, participants, causes: [event_id], summary   <- "why did this happen"
```

### 4.8 Seasonal loop (first pass implemented, M2b)

Full design, with what M2b covers in **bold**:

1. **Environment (climate, plague, raids)**; player interventions later
2. **Cohorts: produce, consume, update needs/grievance, births and deaths**; health later
3. Ideas spread (contact, trade, conquest; charismatic characters boost transmission)
4. Characters: update needs and mood, evaluate ambitions, act via a utility/goal system
5. Polities resolve collective decisions
6. **Promotion** (riot leaders) and **demotion** (faded leaders), plus the notables' lifecycle (M3), then **cohort groups**: movements, merges and statistical splits (M4)
7. **Chronicle records events with causes**

What `Simulator.Step` does per settlement each season (all tunables in `SimParams`):

- **World:** a map of 1.5 × N sites (D37); N settlements (default 50) on the best land, each sized by its site's land (mean 20,000 people × fertility, ±20%), with cohorts per 10-year age band (10 bands, last one open) and occupation: 85% farmers, 10% artisans and 5% soldiers in the working bands (D38), one culture and faith. Per settlement: climate volatility (the site's), raid exposure, and a small personality offset so temperaments differ. Land is 1.3 food-years per person at the start, about the equilibrium; goods start at their equilibrium. Starting age pyramid comes from baseline survival, and starting skills per band from the same growth table aging uses. Stores (1.5 years) and prosperity (1.25) start at their steady-state values. Then **60 years of prehistory** run before year 0 (D22).
- **Climate:** a yearly AR(1) state (persistence 0.4), so droughts can run for years. Each settlement's climate mixes a world-wide state and its own, `√0.5·global + √0.5·local` (D23), so bad years are often shared. The harvest is multiplied by `exp(vol·climate − vol²/2)`.
- **Food and goods (M5, `Economy`):** one harvest a year (autumn) = land × (1 − e^(−4 × farmers' effective labor × tools / land)) × climate, and artisans make goods = 1.4 × their effective labor × materials (D39, D40). Effective labor is weighted by age band and rises with the primary skill (farming, crafting). Each season everyone eats (children and elders less), and stores spoil 4% per season. Food satisfaction = share of need met.
- **Famine:** an episode opens when satisfaction < 0.8 and closes when it is back ≥ 0.95. Severity = peak shortfall. The closed famine enters the cohort history (dated to its end season), so the survivors' formative history includes it.
- **Plague:** local outbreaks at 0.3% per season per settlement with heavy-tailed severity (Pareto from 0.1, index 1.6, capped at 1: median ~0.15, ~8% at 0.5 or more). Extra deaths = 0.5 × severity × band vulnerability, weighted toward the young and old. **Pandemics** (D24): a 0.1% chance per season for the whole world (a `Pandemic` chronicle entry, settlement 0) with severity 0.4-1. Each settlement is reached with probability 0.75 within 4 seasons, at 50-100% of the pandemic's severity, and each outbreak cites the pandemic. Enters history.
- **Raids (safety need):** chance per season grows with stored food (and a little with goods) per head: granaries attract raiders. Severity is reduced by defense: everyone's combat skill plus the soldiers' (D41). Raids kill working-age people, loot stores and knock safety down (it recovers 5% of the gap per season). The raider band (one of 20) is the event's other party. Enters history as the `raid` formative kind.
- **Deaths:** baseline mortality by band plus hunger, plague and raid terms. Deaths above baseline are attributed to their event in the chronicle. People are removed as cohort-average members (`Cohort.Take`), which keeps the cohort's mean and variance.
- **Births:** by band fertility × food satisfaction² × the preventive check (D21; range 0.97-1.42 since D47, floor 0.2 since D25). Baseline mortality and fertility are pre-modern (D25). Newborns take the parent bands' pooled personality distribution and trait frequencies, plus childhood skills.
- **Aging:** 1/40 of each band moves up each season. Movers learn (or decline) skills per the growth table: their mean shifts and individual differences add variance.
- **Grievance:** per cohort, 0-1. It rises with hunger and insecurity (weighted by age, highest for young adults) and decays 8% per season.
- **Notables (M3):** each living notable faces their age band's death hazard (baseline, hunger, plague, raid; the death cites the famine, plague or raid), ages a year each spring (skills change by the growth table at each band), and updates *standing*: × (1 − 0.03) per season, plus 0.1 × max(0, (g − 0.25) / 0.75) × (1 − standing) with g the adult grievance. Prisoners only decay until release. Standing below 0.15 for 5 years → the leader returns to their current band's cohort with current values (D28, D29). A dead or returned leader leaves a house (D30). Own RNG stream per settlement per season.
- **Cohort groups (M4):** after the notables, with their own RNG stream: leaders found or grow factions, members drift back (`FactionAttrition` × (1 − standing), or 8% a season when leaderless), small or close cohorts merge, dead groups dissolve, and every 10 years over-spread cohorts split (section 4.6). Riot grievance weights faction members double (D33).
- **Riots:** when adult grievance passes 0.40 − 0.1 × S (0.45 before D46) (S = the strongest active leader's standing), a per-season chance that rises with grievance, with the settlement's aggression-minus-patience temperament, and × (1 + S) (8-season cooldown). A riot lists the settlement's recent famines, plagues and raids as its causes and vents 40% of grievance. An active leader with S ≥ 0.2 leads it (+0.3 × (1 − S) standing). Otherwise a new **rebel leader** rises from an adult cohort weighted by count × grievance (rebel profile, temperature 1.2 since D26, with a leadership weight), possibly as an heir; the Promotion entry cites the riot. Either way the leader may then be **suppressed**: chance 0.2 × (0.5 + S) × exp(0.3 × aggression z); 35% executions (martyr: adult grievance + 0.15 × (1 − g)), else prison. Past the living-notable budget no one new rises (D27, D28); since M13 the budget scales with the world and storms are capped (D91).
- **Between settlements (M5, `Links`, after every settlement has stepped):** abandonment, trade (D42) and riot contagion (D45) each season; each spring job changes (D40, D41), migration (D43), founding (D44) and branches of movements (D45). Fixed edge and settlement order; streams per season (links) and per settlement per season (jobs).
- **Determinism:** one RNG stream per settlement per season (`hash(seed, settlement, season)`) and one world stream per season (shared climate, pandemics), each with a fixed draw order; `World.StateHash()` hashes the full state.

### 4.9 Contribution model

Character output = `skill × role × tools`. Cohort output = `count × mean skill × tech multiplier`. **These must agree in expectation**, or promoting a person will make the economy jump.

**Implemented (M5, D39):** effective labor is a sum over people of labor share × (0.4 + 0.1 × primary skill), so a cohort's output is exactly the sum of its members' and a character's is the same formula with their own skill and role (1 − 0.5 × standing; 0 in prison). Tools and land saturation apply to the settlement's total. `Test_OutputEquivalence` promotes a farmer, an artisan and a soldier: each occupation's output is unchanged to 1e-12, the character contributes exactly what the cohort lost, and demotion restores it.

### 4.10 Guardrails

- Cap promotions per settlement per season and keep a notable-character budget with an overflow queue (prevents promotion storms).
- Avoid making every notable person extreme. Real history is full of mediocre people in important seats.
- Keep relationship generation lazy; it is where character counts explode.

---

## 5. Architecture and tooling

### 5.1 Repo layout

```
CivSim/
  Core/             pure C#, no Unity references (netstandard2.1, C# 9)
    Rng/ Stats/ Definitions/ Cohorts/ Characters/ Promotion/
    CivSim.Core.asmdef, package.json   (Unity local package)
    Directory.Build.props              (build output to bin~/ obj~/ so Unity ignores it)
  Core.Tests/       dependency-free console test runner
  Core/Simulation/  World, Settlement, SimParams, Simulator (seasonal loop), WorldEvent (chronicle),
                    Groups (M4), Map, Economy, Links (M5)
  Sim.Cli/          headless runner (net10.0): civsim run | batch | people | analyze
  UnityProject/     Unity 6000.7.1f1 project (URP); references ../Core as a local package
    Assets/CivSim/Editor/   CivSim.Editor asmdef + CoreSmokeTest (menu CivSim > Run Core Smoke Test)
```

Unity hookup: `"com.civsim.core": "file:../../Core"` in `UnityProject/Packages/manifest.json` (`file:` paths resolve relative to the `Packages/` folder). Unity writes `.meta` files into `Core/`; they are committed so GUIDs stay stable.

Headless smoke test (needs the Unity CLI, `~/.unity/bin/unity`, and an activated license):

```
unity run UnityProject --no-tail --log-file /tmp/unity.log -- -nographics -executeMethod CivSim.Editor.CoreSmokeTest.RunBatch
```

Exit code 0 means Core compiled and the smoke test passed; the log carries the `[CivSim]` lines.

### 5.2 Determinism rules

1. Own seeded PRNG only. Never `UnityEngine.Random` or `System.Random` in core.
2. Derive per-event seeds by hashing identifying values (never `string.GetHashCode`).
3. Never let iteration order of `Dictionary`/`HashSet` affect results. Use lists or sort by id.
4. `double` everywhere; no `float`.
5. A determinism test (same seed twice gives identical state hash) must stay green.

### 5.3 Tuning approach

Run 1,000+ years across hundreds of seeds headlessly and examine the *distributions* of outcomes (empire lifespans, religion counts, collapse frequency). Emergent-system tuning is done with batch statistics, not by watching single runs.

---

## 6. Milestone 1: implementation record

**Status: complete.** Delivered as `CivSim-milestone1.zip`.

### 6.1 What exists

- `Pcg32` + `SeedMix` (stable seed derivation); matches the PCG authors' reference output
- `RunningStats` (exact add/remove/merge), `NormalMath` (CDF, quantile, truncated tail sampler), `Linear.Cholesky`
- `WorldDefs` (axes, traits with exclusion groups/affinities/modifiers, skills, correlation matrix) and placeholder `DefaultDefs` (6 axes, 8 traits, 5 skills)
- `CohortKey`, `Cohort` (sufficient statistics, `CreateSynthetic`, `Add`/`Remove`), `Character`
- `Promoter` (`Promote`, `Demote`, `Draft`), `PromotionRequest`, `PromotionProfile`, `AxisPin`

### 6.2 Test results (115 checks, all passing)

| Test | What it proves |
|---|---|
| PCG reference vector | RNG is correct and portable |
| Normal CDF/quantile/tail sampler | Math primitives accurate; truncated means match theory |
| RunningStats add/remove | Exact inverse operations |
| Neutral (very high temperature) | Promoted people reproduce cohort axis means/stds, skills, trait frequencies, ages, and the 0.4 ambition-aggression correlation |
| Tail (rebel profile) | Ambition and aggression land in the upper tail; untargeted, uncorrelated axis stays at the mean; defiant trait enriched |
| Pin | Forced tail respected; correlated axes follow the exact conditional distribution; uncorrelated axes unaffected |
| Round trip | Promote 200 then demote them: cohort statistics restored, trait counts exact |
| Conservation | Removing the angriest people leaves a measurably calmer cohort |
| Determinism | Same seed gives identical history hash; different seed differs |
| Coherence audit | Eight sample rebel leaders printed for human review |

### 6.3 Changes from the earlier design (found while building)

1. **Temperature now governs trait tilts** (`tilt^(1/T)`). The first design applied tilts regardless of temperature, which broke "high temperature = random person". Caught by the neutral test.
2. **Trait drafting is independent Bernoulli in shuffled order**, not "sample without replacement by weight". This preserves each trait's cohort frequency; the earlier method would not.
3. **Affinity is normalized** (`exp(a·x − ½aᵀRa)`) so redistributing traits by personality does not change overall frequency.
4. **Axes are unbounded standard-score-like values** (cohorts carry their own mean/std), not a 0-1 range.
5. **Trait counts are signed.** A rare trait drafted from a cohort holding none goes to −1 on removal and back to 0 on return, keeping the round trip exact. `TraitFrequency` clamps to [0, 1].
6. **No per-person skill age adjustment.** Cohorts are age-banded, so it is already baked into the cohort mean.
7. **Pins are relative to the cohort's current mean/std**, which drift as people are removed (this is the conservation behavior).

### 6.4 Known limitations and gaps

- Tests were written against .NET 8 and also pass on .NET 10. Core now compiles and runs in Unity (M1.5, see 6.5).
- Test runner is a plain console app; port to NUnit when convenient (each `Test_*` becomes a `[Test]`).
- Definitions are in code; JSON loading is not implemented.
- A promoted person is a *draw from* the distribution, not a literal member of the stored statistics. Fine for large cohorts; for very small cohorts variance can clamp at zero.
- Skill clamping to [0, 20] nudges low-mean skills up slightly (accepted; test tolerance reflects this).
- One global correlation matrix; per-culture matrices not supported yet.
- Age bands below adulthood can be promoted; nothing enforces a minimum age yet.
- **Audit finding:** affinities make contradictory trait/axis combinations unlikely but not impossible (an earlier run produced a Defiant + Craven leader with high aggression). Decide whether to add hard incompatibility rules (Q-D3).
- ~~**Output-equivalence test not written**~~ Written in M5 (4.9).
- Profiles do not yet weight leadership skill, so rebel leaders' best skills are essentially random.

### 6.5 M1.5: Unity hookup (complete)

- Unity **6000.7.1f1** (latest LTS at the time; Intel Mac, x86_64), installed with the Unity CLI. Project created from the **Universal 3D (URP)** template with `--bare` (no Cinemachine or cloud services); template tutorial assets removed.
- `com.civsim.core` added as a local `file:` package. `CivSim.Core.dll` compiled with **no errors or warnings**.
- `CivSim.Editor` (editor-only asmdef) holds `CoreSmokeTest`, which mirrors `RunHistory` from `Core.Tests` plus a promote/demote round trip. Batch run exited 0 with `Core smoke test PASSED`.
- **Cross-runtime determinism confirmed:** world hash for seed 2024 is `9e69c4b8e9590735` (seed 2025: `e9a6788dd05ef51c`) under both Unity's Mono and .NET 10 (Unity's bundled SDK, 115/115 checks). Keep these values as the reference; a change to them means history changed.
- Not done: NUnit port, Unity Test Framework tests, a runtime (player-build) check of Core under IL2CPP.

### 6.6 M2a: Formative history (complete)

- New: `CohortEvent` + `CohortHistory` (Cohorts/), `FormativeEventDef` + `WorldDefs.Events` and formative settings (Definitions/), `FormativeExperience` + `Character.Backstory` (Characters/), `Linear.TryCholesky`. `Promoter.Draft` applies formative history; `Promoter.Relevance` is public.
- Design decisions D13-D15 (mean-zero nudges, structured backstory, profile-alignment relevance).
- Tests: 204 checks pass (89 new). New tests cover the ring buffer, the neutral test rerun on a cohort with five events (means, stds, correlation, trait frequencies, skill means all preserved; marked shares equal exposure), the selection shift (a patience trigger picks famine survivors 70%+ vs 60% base; survivors lean hoarder), the age window (out-of-window history leaves draws bit-identical; partial windows mark only the old enough), backstory/biography shape and relevance, the round trip with history, and determinism.
- **Reference hashes:** seed 2024 without history is still `9e69c4b8e9590735`. With the 3-event history in `RunHistory(seed, true)` it is `2fcb2f09edfd4088`. Both match under Unity's Mono and .NET 10, and the Unity smoke test now asserts both.

### 6.7 M2b: Sim.Cli and the seasonal loop (complete, first pass)

- New: `Core/Simulation/` (`SimParams`, `World`, `Settlement`, `Simulator`, `WorldEvent`, `Profiles`), `Cohort.Take/Absorb` + `PopulationSlice`, `RunningStats.TakeAverage/Shift`, `Cohort.Grievance`, cohorts can share a `CohortHistory`, a `raid` formative event kind. `Sim.Cli/` (`civsim run | batch | people`).
- Decisions D16-D21. Toolchain: .NET 10.0.405 SDK in `~/.dotnet` (Microsoft's install script; PATH not changed); Core.Tests retargeted to net10.0.
- Tuning found: (1) with fertility responding only to current hunger, population sat at the food limit, with 23 famines per settlement per century, hence the preventive check (D21). (2) Famine severity saturated (42% at 1.0), so severity is now the plain peak shortfall (mean ~0.56).
- **Startup transient fixed** (after the first walkthrough).
  - The cause was all settlements starting at 20,000 people while land per person ranged 0.93-1.67. Poor settlements starved down (×0.81 by year 30) and rich ones boomed (×1.21). Stores also started at 0.5 years against a steady state of ~1.5.
  - Starting every settlement at the mean equilibrium overcorrected: famines then ran at 0.78 vs 1.8 per settlement per century for ~45 years, because the real steady state has a spread of settlements near and far from their limits.
  - Fix (D22): equilibrium start plus a 60-year burn-in. Famines in years 0-14 are now 1.93 vs 1.70-1.90 in later slices (40 seeds). Seed 42: 14 famines in years 0-14 (was 49).
  - Found on the way: `WorldEvent.IsOpen` used `EndSeason = -1` as a sentinel, which breaks with negative seasons. It's an explicit flag now.
- **Batch baseline** (100 seeds × 50 settlements × 300 years after year 0, ~50 s), p10 / p50 / p90:

  | metric | p10 | p50 | p90 |
  |---|---|---|---|
  | final population / initial | 0.97 | 1.00 | 1.02 |
  | famines / settlement / century | 1.57 | 1.85 | 2.06 |
  | plagues / settlement / century | 1.06 | 1.19 | 1.29 |
  | raids / settlement / century | 7.0 | 7.6 | 7.9 |
  | riots / settlement / century | 0.49 | 0.59 | 0.70 |
  | famine deaths over 300 years / initial pop | 23% | 28% | 32% |
  | notable characters | 73 | 89 | 105 |
  | with a formative backstory | 53% | 61% | 67% |
  | settlements collapsed | 0 | 0 | 0 |

- **Legibility check** (`civsim people`): leaders print with their formative events, and the riot that raised them with its causes. For example: "Age 24: survived a famine" → riot caused by a famine that killed 1,788.
- Tests: 257 checks pass (53 new): flows keep statistics exact; loop determinism; aging alone conserves people, moves 1/40 per season, and keeps band skills stationary; the default world is stable for 200 years; scarcity produces famines, history entries, riots citing famines, and riot-caused promotions with famine backstories; raids name their band, kill, depress safety and enter history; the notable budget holds.
- **Reference hash:** `SimParams { Settlements = 8, PopulationPerSettlement = 10_000 }`, seed 7, 400 seasons after year 0 → `8cdedf23eaf658f5` (was `decab807a5478e9f` before the burn-in), identical under Unity's Mono and .NET 10. The Unity smoke test asserts it.
- Tests: 272 checks after the burn-in fix (a new test checks that the early famine rate matches the steady state, prehistory has negative seasons and no promotions, and founders start with history).
- Fixed while testing: the starting age pyramid broke with zero mortality (division by ~0).
- The baseline and hash above are superseded by the balance pass (6.8).
- **Limitations:**
  - Aggregates were very stable across seeds, because 50 independent settlements average out (partly addressed in 6.8 by shared climate and pandemics). Lasting divergence needs interaction (M5 graph, polities).
  - Personality can't drift across generations (newborns copy the parents' distribution).
  - Characters don't act, age or die.
  - Famines are dated to their end season in cohort history.
  - Raiders are exogenous.
  - Every number is a placeholder to tune.


### 6.8 Balance pass: realistic vs. random (complete)

- New: `civsim analyze` (`Sim.Cli/Analyze.cs`) runs many worlds and reports:
  - demography
  - event rates and tolls
  - structure (does climate predict famine, do riots cite causes)
  - variety between settlements and between worlds
  - recovery from shocks
  - leader temperaments

  Defaults: 30 seeds × 50 settlements × 300 years, ~15 s.
- Changes (D23-D26): shared climate, heavy-tailed plague and pandemics, pre-modern demography, rebel temperature 1.2. Code: `WorldEventType.Pandemic` (settlement 0 = the world), `Settlement.Climate` (mixed) and `PendingOutbreaks`, `World.GlobalClimate`.
- **Before / after** (`civsim analyze`, seeds 1-30):

  | metric | before | after |
  |---|---|---|
  | life expectancy at birth (baseline) | 43.6 | 30.8 |
  | reach age 10 | 70% | 54% |
  | crude birth / death rate per 1,000 | 25 / 25 | 35 / 35 |
  | famines / plagues / riots per settlement per century | 1.82 / 1.19 / 0.60 | 1.77 / 1.50 / 0.60 |
  | worst plague toll in a settlement (p99 / max) | 17% / 17% | 54% / 56% |
  | pandemics | none | 1 per ~240 years per world; median 21% of the world dies (max 34%) |
  | famines in shared bad years (≥10% of settlements) | 1% | 48% |
  | world population at year 300 / year 0 (p10-p90) | 0.97-1.01 | 0.87-1.15 |
  | each world's lowest point vs year 0 (median) | 0.96 | 0.82 |
  | famine within 12 months of a very bad harvest | 15.6% | 14.4% |
  | riots citing a cause | 95% | 95% |
  | famine dispersion between settlements (1 = pure luck) | 3.1 | 3.8 |
  | rebel leaders Defiant / less aggressive than cohort | 91% / 2% | 54% / 10% |

- **Batch baseline** (`civsim batch --seeds 100 --years 300`), p10 / p50 / p90:

  | metric | p10 | p50 | p90 |
  |---|---|---|---|
  | final population / initial | 0.86 | 1.00 | 1.13 |
  | famines / settlement / century | 1.35 | 1.80 | 2.19 |
  | plagues / settlement / century | 1.13 | 1.47 | 1.93 |
  | raids / settlement / century | 7.1 | 7.6 | 8.0 |
  | riots / settlement / century | 0.45 | 0.60 | 0.75 |
  | famine deaths over 300 years / initial pop | 20% | 28% | 36% |
  | notable characters | 67 | 90 | 112 |
  | with a formative backstory | 55% | 59% | 67% |
  | settlements collapsed | 0 | 0 | 0 |
- **Reference hash:** same setup as 6.7 → `004e2775f649bedd` (was `8cdedf23eaf658f5`), identical under Unity's Mono and .NET 10. The Unity smoke test asserts it. The M1 and M2a hashes are unchanged.
- **Tests:** 285 checks (13 new).
  - Two settlements' climates correlate at the shared share (0.5, and 0 when sharing is off), and the mixed climate keeps unit variance.
  - A forced pandemic is a world event, reaches ~75% of 40 settlements within the spread window, is cited by every outbreak, and kills over 5% of the world.
  - Local plague severity has the Pareto median (0.154) and tail share (~7.6% at 0.5 or more).
- Note: `unity run UnityProject` resolved a same-named scratch project, so pass the absolute project path.
- **Still open:**
  - Raids stay mild (max toll 1.5%). Devastating sacks belong with conflict and polities.
  - Pandemics rarely cause riots (plague is cited by 2% of riots). Fear and scapegoating could come with the ideas system.
  - Settlements still return to their land's limit. Long-run divergence (growth, decline, abandonment) needs the economy and the settlement graph (M5).
  - The reference ranges are rough agrarian figures, not calibrated to a period or region.

### 6.9 M3: Character lifecycle (complete, first pass)

- Design answers: movements with suppression (Q-D11), fade after quiet years (Q-D2), current values (Q-D1), lazy heirs (Q-D8). Decisions D27-D30.
- New: `CharacterStatus` and lifecycle fields on `Character`; `Settlement.Notables` and `Houses`; `World.LivingNotables`; events `Suppression`, `Death`, `Return` (with a `Detail` text); `PromotionRequest.InheritAxes`/`Heritability` and the heir pull in `Promoter`; `Simulator.StepNotables`, `Suppress`, `Die`, `Return`. `civsim run` prints leader fates, `civsim people` shows age at rising, fate, riots led, peak standing and house; `civsim analyze` has a lifecycle section (H).
- **Results** (`civsim analyze`, seeds 1-30):

  | metric | value |
  |---|---|
  | riots per settlement per century | 0.67 (was 0.60; leaders and martyrs add some) |
  | riots led by an established leader | 20%; mean 1.25 riots per leader, max 5 |
  | riots ending in suppression | 34% |
  | leader fates | 42% died, 15% executed, 39% faded back, 4% alive at the end; 27% ever imprisoned |
  | years as a notable (ended) | p10 0, median 15, p90 26; median age at the end 50 |
  | heirs | 19% of leaders; ~13 houses with 2+ members per world; largest 9 members |
  | living notables at year 300 | ~3 per world (the budget now counts the living) |

- Example (seed 42, `civsim people`): character 16 in settlement 17 is heir to the house of character 8, leads two riots, is imprisoned for 10 years, is released and dies aged 74.
- **Reference hash:** same setup as 6.7 → `f29352c24b1cd91a` (was `004e2775f649bedd`), identical under Unity's Mono and .NET 10. M1 and M2a hashes unchanged.
- **Tests:** 309 checks (23 new; two M2b checks updated for the new rules: every riot has a leader, new or established; the budget caps *living* notables).
  - Demotion folds in a grown skill; personality sums are unchanged.
  - Heir pull: heritability 0 changes nothing, 1 reproduces the ancestor, 0.5 adds half the ancestor's z.
  - Loop: living notables age one year each spring; living counts agree three ways; deaths, returns, suppressions and executions link to the right characters and events; established leaders lead later riots; prisoners are released; some deaths cite a famine, plague or raid.
  - Heirs follow an ended member of their own house in their settlement; houses span generations; houses are forgotten after 100 years.
- **Limitations:**
  - Authority is abstract (no polity decides to suppress).
  - Leaders don't move between settlements, form groups, or do anything but lead riots.
  - Heirs are any adult with the house's tendencies (no age or kin checks), and drift toward extremes (Q-D12).
  - Personality and traits don't change during a notable's life; only skills and age do.

### 6.10 M4: Cohort splitting and merging (complete, first pass)

- Design answers: movement factions as the event-driven trigger; build the statistical split now. Decisions D31-D35.
- New:
  - `CohortKey.Group` (main cohorts hash as before)
  - `Settlement.Bands` (lists) with `Main`, `Find`, `AllCohorts`, `CountInBand`; `Settlement.GroupIds`
  - `CohortGroup`, `World.Groups`, `World.CharacterById`
  - `RunningStats.Subtract`, `Cohort.Carve`/`TakeAll`
  - `Splitter` (`TakeTilted`, `SplitTwoMeans`)
  - `Groups` (`Step`, `Found`, `Recruit`, `TakeOver`, `MergeBack`, `StatisticalSplits`, `Distance`)
  - `Profiles.Follower`
  - events `Faction`, `FactionEnd`, `Split`, `Merge`
  - `civsim run` prints a movements line, `people` shows founding and dissolution, and `analyze` has a groups section (I).
- **Results** (`civsim analyze`, seeds 1-30): 13% of leaders found or take up a movement (0.07 per settlement per century; 12 takeovers). Peak size median 765 (p90 1,086), about 5% of a settlement's adults while it lasts. Lifetime median 10 years (p90 15). 6% of riots are led by a movement's leader. No statistical splits (spread never reaches 1.5× baseline). Other metrics unchanged: riots 0.67 per settlement per century, demography, and leader fates.
- **Tuning found:**
  - The first minimum cohort size (200) was larger than a faction's slice of one band in a 20,000-person settlement, so movements dissolved the moment they formed. Separate minimums for cohorts, factions and split halves fixed it.
  - Sweep of founding standing 0.5-0.6 and recruitment 1-2%: the share of leaders with a movement ran 9-21% while riot rates barely moved. Chose 0.55 / 2%.
- Example (seed 42): character 4 rises in year 41, founds a movement of 753 followers in year 42, leads another riot and is imprisoned; the movement dissolves while they are in prison.
- **Reference hashes:** the 6.7 setup → `5b10b94a3f35529d` (was `f29352c24b1cd91a`). A new groups reference world (10 scarce settlements, seed 11, 100 years, movements at standing 0.5, splits forced on by a 0.95 threshold; 815 groups) → `e25ef693ad59f223`. Both are identical under Unity's Mono and .NET 10, and the smoke test asserts both. M1 and M2a hashes unchanged.
- **Tests:** 339 checks (30 new).
  - Subtract and carve are exact.
  - A tilted split takes more aggressive, less patient, angrier people, conserves everything, and keeps the rest valid. No tilt gives an average slice.
  - 2-means splits an over-spread axis into tighter halves on opposite sides, which neither re-merge nor re-split, and refuses splits below the minimum size.
  - Group operations conserve people, statistics, traits and grievance over 400 seasons of a scarce world.
  - In the loop:
    - The main cohort stays first, and no cohort lingers under the minimum.
    - Factions are more aggressive than their band's main cohort, and aging carries members into older bands.
    - Dissolved movements leave nobody behind, and live movements point to a live leader.
    - Dissolutions cite their founding, and ordinary dynamics never split.
  - The groups reference world is deterministic.
- **Limitations:**
  - Factions are only riot amplifiers. They don't own resources, hold beliefs, migrate or spread between settlements (Q-D13).
  - Newborns of faction members join the main cohort.
  - Statistical splits are idle until populations mix.
  - Drafting 200 people per band per recruitment is the main cost. It is fine at today's scale (~18 s for `analyze`).

### 6.11 Balance check after M3-M4

- Runs: `civsim analyze` with 60 seeds × 300 years (compared with 6.8), 20 seeds × 1,000 years, and a per-century drift table (12 worlds × 1,000 years).
- **Unchanged since the balance pass (6.8):**
  - demography (life expectancy 31, rates 35 per 1,000)
  - famine 1.76, plague 1.51 and raid 7.6 per settlement per century, and their tolls
  - pandemics (one per ~230 years per world, ~21% of the world dies)
  - climate → famine links (15% after a very bad harvest, ~0 after a normal one)
  - variety between settlements (famine dispersion 3.8) and between worlds (population 0.87-1.11× at year 300; lowest points median 0.80×)
  - recovery from shocks (median 17 years)
  - leader temperaments (54% Defiant, 8% calmer than their cohort)
- **Changed on purpose:** riots 0.60 → 0.68 per settlement per century (leaders, martyrs, movements); settlements with 3+ riots in 300 years 29% → 33%.
- **Long runs (1,000 years):**
  - No drift: per-century famines 1.4-1.9, riots 0.49-0.68 (shared-climate eras), adult grievance 0.161-0.166, population 1.01-1.06× year 0.
  - Living notables don't accumulate (2.5 per world at the end), cohorts don't build up (max 14 per settlement), heirs' aggression stays at z 1.7, and no settlement collapses.
  - Over 1,000 years, 75% of settlements riot 3+ times and 3% never have a famine.
- **Found and fixed:** 7-8% of riots cited no cause. They came 2-3.5 years after the last shock, just past the 2-year cause window, now that factions keep grievance longer and leaders lower the riot threshold. D36 makes every riot cite its lingering cause or its leader's previous riot: riots citing a cause rose 92% → 100%. Hashes unchanged.
- **Noted, not changed:** the heir share ramps from 6% in the first century to ~30% after, because no one is promoted during the burn-in, so no houses exist at year 0.

### 6.12 M5: Settlements, resources, and economy (complete, first pass)

- Design answers: an abstract graph; food and goods with three jobs (farmers, artisans, soldiers); trade, migration, founding new settlements and spreading movements along links; notables work by their own skill. Decisions D37-D46.
- **New code:**
  - `Map` (sites, links, terrain), `Economy` (effective labor, production, prices, defense, job changes) and `Links` (abandonment, trade, contagion, migration, founding, branches)
  - `Splitter.TakeShifted` (exponential-tilt carve, no drafts)
  - On `Settlement`: site, materials, goods, artisan target, raid pressure, trade and migration counters, founding and abandonment
  - `Groups.Branch` and `DissolveAll`; `World.Sites`, `Edges` and `AddSettlement`
  - Events `Migration`, `Founding`, `Abandonment`
  - `civsim run` prints settlements, jobs, goods and migration; `analyze` counts settlement-years (settlements come and go) and has an economy section (J)
- **Results** (`civsim analyze`, seeds 1-30, 300 years):
  - **Balance kept:**
    - famines 1.65, plagues 1.51, raids 7.8 and riots 0.70 per settlement per century
    - demography (life expectancy 31), pandemics (one per 237 years per world), leader temperaments and lifecycle, and recovery times
  - **Jobs:** artisans 16% of labor at the median (p10 3%, p90 29%), soldiers 2.6% (p90 5%). Artisan share follows local materials (correlation 0.90) and not fertility (−0.02): settlements specialize.
  - **Goods and trade:** goods per person 0.5 / 1.4 / 3.4 (p10 / median / p90). Food moved between settlements is 6.7% of the harvest. The top 10% traders have more links (4.1 vs 3.6) and twice the goods per person.
  - **Migration:** 3.2 migrants per 1,000 people a year; 0.3 chronicled moves per settlement per century.
  - **Growth:**
    - About 11 settlements are founded per world (50 → 61), and they grow to a median 16,600 people.
    - World population at year 300 is 0.99 / 1.18 / 1.30 × its start (p10 / median / p90). Each world's lowest point is a median 0.88× its start.
    - No settlement was abandoned.
  - **Unrest:** 115 movement branches in 30 worlds; 14% of riots cite a neighbour's riot.
- **Changed and why:**
  - **Famines vary more between settlements:** dispersion 3.8 → 10.4, and 35% of the starting settlements never starve (was 16%). Connected, well-traded places are buffered; isolated and craft-heavy ones are exposed.
  - **Riot causes:** riots citing famine fell from 84% to 61%, while 53% cite raids and 14% a neighbour's riot.
  - **Movements:** smaller (peak median 460) and fewer takeovers, since they recruit from farmers only.
- **Found while building:**
  - **The artisan target ratcheted down:** artisans dwindled to 3-4% while earning 50% more than farmers, because the target followed the current share and young bands always lag (D40).
  - **Goods value:** first set so artisans earned half of farmers' income at the start; 1.7 makes the starting mix close to equilibrium (premium ≈ 1).
  - **Goods lure:** a lure of 0.5 pushed raids to 11-12 per settlement per century; 0.1 restores ~7.8.
  - **Founding:** at harvest/need < 1.25 and 3% a year every world filled all 25 free sites; 1.05 and 2% leave growth varied (7-14 foundings).
  - **Riots fell to 0.42:** trade and migration relieve hunger, so the threshold went to 0.40 (D46).
- **Reference hashes:**
  - the 6.7 setup → `3e0bc9bdb5133adc` (was `5b10b94a3f35529d`; this small world now founds settlements)
  - the groups reference world → `83a24dc95597819e`
  - Both are identical under Unity's Mono and .NET 10. M1 and M2a hashes are unchanged.
- **Tests:** 398 checks (59 new).
  - **Map:** connected, spaced, deterministic per seed; terrain spread near its parameters; neighbours correlated.
  - **`TakeShifted`:** exact shift, spread kept, conservation, guard.
  - **Output equivalence:** all three jobs, agitation and prison.
  - **Jobs:**
    - artisans out-craft and soldiers out-fight farmers of their age
    - job changes conserve each band
    - specialization by materials
  - **Trade:** feeds an empty granary, and conserves food and goods without losses.
  - **Migration:** conserves people and food, drains a miserable place at most 3% a year, takes the curious, and chronicles big moves.
  - **Founding and abandonment:** both conserve people; a new settlement is linked to its parent, has its site's land, and runs; an abandoned one stays empty.
  - **Contagion:** raises neighbours' grievance and is citable.
  - **200-year loop:** deterministic, with foundings and migration; stores and goods stay finite, job shares stay in range, and artisans and farmers earn about the same.
  - The stability and burn-in tests now run with founding off, since founding grows the world on purpose.
- **Limitations:**
  - One price per settlement, no markets, merchants, ownership or inequality within a settlement (Q-D14).
  - Goods are a single good.
  - Only farmers migrate or found settlements; children of artisans start on the farm.
  - Growth stops once free sites are taken, until technology raises yields (Q-D15).
  - `analyze` is slower (46 s vs 18 s) with ~28 cohorts per settlement.

### 6.13 Balance check after M5

- Runs: `civsim analyze` with 60 seeds × 300 years and 20 seeds × 1,000 years, plus a per-century drift table (12 worlds × 1,000 years).
- **Stable over 1,000 years:** per-century famines 1.5-2.0, riots 0.6-0.8, raids 7.3-7.6, adult grievance 0.15-0.16, artisans 15-16% of labor, goods per person 1.5-1.6, living notables 3-7. Settlements grow from 50 to ~72 as free sites fill (population 1.10× after the first century, 1.40× by year 1,000), then can't grow further (Q-D15).
- **Found: a famine trap.** Over 1,000 years famines were extremely concentrated (dispersion 36; 19% of settlements never starved, the worst fifth averaged 67 famines). They were predicted by *poor materials* (r = −0.59) and *few artisans* (r = −0.69), not by climate (r = 0.21). Farming towns paid for goods with food down to the half-year trade reserve, so any bad harvest became a famine, while craft towns bought food every season.
- **Fix (D47):** goods are paid only from stores above 1 year. That halved famines (0.95), so the preventive check moved from 1.0-1.45 to 0.97-1.42 (sweep: 0.95 already gives 2.25 famines; it is a sensitive knob).
- **After the fix:**
  - **Rates:** famines 1.55 over 300 years and 1.70 over 1,000; riots 0.70 and 0.74; raids 7.6 and 7.5.
  - **Famine dispersion:** 4.0 over 300 years (16% never starve; 3.8 and 16% before M5) and 10.7 over 1,000 years (9.4 in 6.11). The famine-prone fifth are now the harsh-climate settlements.
  - **Riots:** the worst settlement's count over 1,000 years fell from 69 to 31.
  - **Jobs and trade:** artisans' p10 rose from 2.6% to 5.8%, specialization stays at a 0.89 correlation with materials, and food trade is 4.9% of the harvest (was 7.0%).
  - **Growth:** world population 1.21× at 300 years (p10 1.04, p90 1.39), with 14 foundings per world.
- Reference hashes: the 6.7 setup → `727cedc09c1e11da`, the groups reference world → `1726483257679e5f`; both identical under Mono and .NET. 398 checks pass.

### 6.14 M6: Ideas (complete, first pass)

- **What exists:**
  - `Idea` (kind, name, axis effects, appeal, founder, parents, holders) in `World.Ideas`.
  - `IdeaSet` per cohort and slice (D48); `Character.Ideas` and `FoundedIdea`.
  - `IdeaSystem.Step` each spring before the links step, so exposure sees last year's trade: founding, spread, variants, blends, then bookkeeping (holders, extinction, majority beliefs and each settlement's `IdeaEffect`).
  - Promotion takes a person's ideas out of the cohort counts; returning puts them back. Newborns take their parents' ideas.
  - Effects in the loop (D51): riot temperament, grievance decay, food gifts.
  - New chronicle events: IdeaFounded, Schism, Syncretism, Conversion (a belief newly holding a majority), IdeaExtinct (only ideas that peaked at 1,000+ holders).
  - `civsim run` prints the ideas and the five most held.
- **Tests:** 421 checks, all passing. They cover exact idea counts through take, absorb, take-all and clamp; both sides of a small split staying consistent; migration conserving holders; settlement effects; blending; and a 150-year world in which ideas are founded, spread, are carried by promoted people and stay consistent, deterministically.
- **Found while building:**
  - Local variants cascaded: an idea that arrived as a variant was never "seen" locally, so it varied again every year, and variants varied in turn (46 → 1,825 ideas in 20 years). Now the roll happens once per idea and settlement, and only founded or blended ideas vary.
  - Summed custom effects grew without bound (aggression +7); they now average once shares pass 1.
  - Stochastic rounding of a small take could leave more believers than people behind; `IdeaSet.Portion` now bounds both sides.
  - Rebel founders make ideas impatient; a two-sided consolation effect raised riots by a fifth (D51).
- **Balance (60 worlds × 300 years, vs 6.13):** famines 1.55 (1.55), riots 0.71 (0.70), raids 7.58 (7.58), famine dispersion 3.95 (4.03), world population 1.22× (1.21×), movements 0.08 per settlement-century (0.07). Ideas (16 worlds): about 14 per world in 300 years (6 beliefs), 3.4 schisms and variants, 1.8 blends, 45 conversions; 56% of people hold a belief, the largest faith holds about half the world, and 1-3 faiths hold a majority somewhere.
- **Known gaps:**
  - Idea content is abstract.
  - Founders are all riot leaders (Q-D16).
  - Ideas rarely die out.
  - The seed-7 loop reference has no ideas yet (none are founded in its first 100 years); the groups reference world covers them.
- Reference hashes: 6.7 setup `727cedc09c1e11da` (unchanged), groups reference world `b4ea5470f573ef1d`; both identical under Mono and .NET.

### 6.15 Speed pass and NUnit (standing work)

- Done by a parallel agent in its own worktree, then merged after M6.
- **Speed:** results stay bit-identical. Same draws and the same order of floating-point operations; `analyze` output byte-identical; all reference hashes unchanged under .NET and Mono.
  - Deaths and aging use an allocation-free `Cohort.TakeInto`, and group merges use `Cohort.AbsorbAll`. Both carry idea counts with the same draws as `Take` and `TakeAll`.
  - The promoter uses flat matrices and memoizes an exact normalizer term.
  - Trade and migration compute each settlement's population and consumption once per pass.
  - `Analyze.cs` does single-pass lookups instead of scanning the whole chronicle per character.
  - Result: `analyze` (60 × 300) takes 86 s instead of 193 s. Before M6, 30 × 300 went from 54 s to 17 s.
- **NUnit:** `Core.Tests.NUnit` (NUnit 4) compiles `Core.Tests/Program.cs` in as a linked file and runs each `Test_*` method as its own test; 52 of 52 pass.

### 6.16 Unity viewer (first pass)

- Built by a parallel agent in its own worktree against the M5 Core, then merged after M6. It uses only Core's public API.
- **Scene:** `Assets/CivSim/Scenes/Viewer.unity`, with runtime scripts in `Assets/CivSim/Runtime` (asmdef `CivSim.Runtime`):
  - `ViewerApp`: the world and the seed.
  - `SimClock`: steps on the main thread with a frame budget of at most 8 seasons a frame (64 in fast-forward) and 25 ms. New worlds are built on a worker thread, since Core has no static mutable state.
  - `MapView`: discs and links under an orthographic camera. Discs are sized by population and coloured green (normal), red (famine), yellow (recent riot) or grey (empty site); the selection has a ring.
  - `ViewerUI`: UI Toolkit panels for the settlement, notables, character biography and chronicle (newest first, filterable by settlement). Clicking a chronicle row that names a character opens that character.
- **Editor tools:**
  - `CivSim > Build Viewer Scene` (`ViewerSceneBuilder`) builds the scene and its assets from code.
  - `CivSim > Run Viewer Check` (`ViewerCheck.RunBatch`) runs 22 checks: map objects match sites and links, disc colours, picking, chronicle order and filter, panels, and the clock. It passes on the current Core.
  - The builder can also make a macOS player, and the player has a `-civsimCapture <png>` screenshot hook.
- **Known gaps:**
  - Characters show as "Character #id" (Core never sets `Character.Name`).
  - The viewer doesn't show ideas yet.
  - Real mouse input was only tested in code.
  - A season takes 9-20 ms on this Intel Mac, so fast-forward is about 1-3 seasons a frame.

### 6.17 M7: Religion (complete, first pass)

- **What exists:**
  - `Temple` in `World.Temples`, one per settlement at most.
  - `ReligionSystem.Step` runs each spring after the ideas step:
    - temples close, grow in authority, take the tithe, are founded, and keep a high priest
    - prophets rise after crises
    - pilgrims bring offerings to holy sites
    - rivalries form between linked settlements of different faiths
  - Seasonal hooks in the loop: relief before the food step, order in the riot threshold, legitimacy in suppression, persecution in grievance, rivalry in raid chance (rival raids cite the rivalry) and riot contagion, and crises of faith in idea spread.
  - `Character.Role` (Rebel, Priest, Prophet). `Idea.Temples` and `Idea.HolySite`.
  - New chronicle events: TempleFounded, TempleClosed, Rivalry, HighPriest and Prophet. Priests and prophets don't use the Promotion event, so riot-leader statistics stay clean.
  - `civsim run` prints a religion line; `analyze` counts riot leaders only in its leaders section.
- **Tests:** 443 checks, all passing.
  - A temple is founded by a majority faith, with a holy site and a high priest.
  - Tithe and relief work; there is no relief when stores suffice.
  - Order and persecution apply, and closing a temple returns its stores.
  - A 200-year world has religions, priests and prophets. Prophets' beliefs cite their crisis, only rebels lead riots, temples are consistent, and runs are deterministic.
  - Two older tests now count rebels only. Priests and prophets no longer found houses: houses are rebel dynasties.
- **Balance (60 worlds × 300 years, vs 6.14):**
  - Famines 1.45 (1.55; temple relief), riots 0.74 (0.71), raids 7.58 (7.58), famine dispersion 4.12 (3.95), world population 1.23× (1.22×).
  - Living notables at the end: 63 per world (4.8), most of them high priests.
  - Religion probe (12 worlds): 4.4 religions per world, temples in 85% of settlements, 4.2 majority faiths, about 21 prophets, 20 schisms, 25 rivalries; about 10% of raids cite a rivalry.
- **Known gaps:**
  - Temples have no wealth or clergy as an occupation (the tithe stands in for them).
  - Rivalry raises raids by outside bands rather than settlements fighting (conflict and conquest comes later).
  - High-priest turnover gives about 325 priests per world in 300 years.
  - Story text for the new event types is generic until the storytelling layer learns them.
- Reference hashes: 6.7 setup `2762fd59fcfd1515`, groups reference world `983465ef58f1592a`; both identical under Mono and .NET.

### 6.18 Storytelling layer (first pass)

- Built by a parallel agent in its own worktree, then merged after M7. `Core/Story` is read-only over a `World`: no RNG draws, no state changes, no effect on `StateHash` (tested).
- **What exists:**
  - `Names`: people, places, houses and raider bands, as a pure function of the seed and the id. Places, houses and bands come from a keyed permutation, so they are distinct within their name space. `Character.Name` stays unset.
  - `StoryIndex`: one-pass lookups over the chronicle.
  - `EventText`: a noun form and a sentence form for every event type, including M7's temples, rivalries, high priests and prophets. Some counts are parsed from `Detail` strings, so changing those strings drops facts quietly.
  - `Explain`: a bounded, de-duplicated walk back through the causes. It is oldest first, keeps every direct cause and is safe on cycles. Output covers why, who, how it came about and what followed.
  - `Biography`: a life story from structured data (birth, early life, rise, riots, movements, ideas, priesthood or prophecy, house, fate, legacy).
  - `Timeline`: notable events by a significance score, in decades or centuries, with a summary per section (temples, prophets and rivalries included). A 300-year world gives a 60-entry page.
- **CLI:** `civsim why <eventId>`, `civsim bio [id]` and `civsim timeline [--settlement N|name] [--by decade|century]`.
- **Tests:** `Core.Tests/StoryTests.cs`, 41 checks, also linked into the NUnit project. They cover names, explanations on synthetic deep, wide and cyclic graphs, timeline bounds and order, a biography for every character (priests and prophets included) and read-only behaviour. 484 checks in all.
- **Known gaps:**
  - Populations aren't recorded over time, so significance measures deaths against the starting settlement size.
  - The text is English templates only (Q12).
- **Second pass** (a parallel agent, merged after M7):
  - **Names:** names everywhere, from `Core/Story`, with map labels for the largest settlements and hover text.
  - **"Why?" panel:** clicking a chronicle row opens its explanation, with clickable causes and back navigation.
  - **Character panel:** uses `Biography`.
  - **Tabs:** a Timeline tab (world or settlement; entries open their "Why?"), and a Faiths tab with the top ideas, their holders, settlements and founders.
  - **Ideas:** each settlement's beliefs and customs with their shares, and a Faith map mode that colours settlements by majority belief (stable hue per idea) with a legend.
  - **Player options:** `-civsimSeed` and `-civsimYears`.
  - **Viewer check:** 48 checks, passing on the M7 Core.
  - **To watch:** one of three player runs rendered garbled text (an intermittent Unity text-atlas problem on this Mac; an identical rerun was clean).
  - **Core requests:** structured links from `Explain` (the viewer parses `#id` tokens), and a per-settlement list of held ideas.
- **Third pass** (a parallel agent, merged with M8):
  - **Map:** temples as diamonds in their faith's colour (larger in Faith mode), holy sites as gold stars, rivalry lines over links between temples of different faiths (width by strength, the same formula as Core). The Faith legend separates religions (with temple and majority counts) from plain beliefs.
  - **Temple section** in the settlement panel: faith, founding, authority, stores, relief, this year's tithe and pilgrims' offerings, holy site, rivals, and the high priest (opens the biography). Notables are grouped as rebels, priests and prophets; the Faiths tab lists religions first.
  - **History tab:** `HistoryRecorder` samples once a year (bounded at 1,000 samples by merging pairs) and `LineChart` draws with `Painter2D`: world population, settlements and temples, famines/riots/raids per year, the top 5 ideas, and the selected settlement's population, food stores and majority faith.
  - **Viewer check:** 74 checks (history samples against the world, yearly event counts against the chronicle, temple panel against Core); passing with M8.
  - **Garbled text in the player:** 3 of 10 player runs. Likely cause (unconfirmed): the panel uses Unity's dynamic default font atlas; the suggested fix is a `PanelTextSettings` with pre-baked font assets, which needs a font with a suitable licence.
  - **Core requests:** lifetime tithe and offering totals on `Temple`; a public rivalry-per-link value.
- **Fourth pass** (a parallel agent, merged with M9):
  - **Map:** Technology mode (settlements by techniques known) and Soil mode (by soil quality), each with a legend; selecting a technique rings its knowers and the first inventor.
  - **Technology section** in the settlement panel: techniques by domain with year and source, effects in plain words, soil and land, hardship memories, the likeliest inventions, techniques lost here. A Technology tab lists all 14 with tier, drivers, prerequisites, effects, first inventor (opens Why?), inventions, losses and reach.
  - **History:** mean techniques known, median soil, inventions and losses per year, and each settlement's techniques and soil.
  - **Viewer check:** 95 checks; after M9 the notables list also groups rulers.
  - **Core requests:** an event lookup by id, an `InventionRate` that never allocates, and a per-settlement list of lost techniques. The agent also noted pottery churning (invented and lost repeatedly) in some worlds.
- **Fifth pass** (a parallel agent, merged with M10):
  - **Map:** a Polities mode: discs by polity (stable hue), independents grey, capitals as squares, realm lines over links between members, rivalry hidden; a selected polity's members are ringed in any mode. Legend of the largest standing polities.
  - **Polity section** in the settlement panel (government, capital, ruler and house with years in power, legitimacy and its four terms, laws, treasury, granary, taxes, burden) and a **Polities tab** (standing and recently ended polities, a detail view with members and the polity's chronicle; new event types such as M10's appear through `EventText`).
  - **History:** polities standing, share of settlements in a polity, mean legitimacy, and a per-settlement polity strip.
  - **Viewer check:** 119 checks; after M10 the notables list also groups generals, and war text names places instead of ids.
  - **Core requests:** `Polity.RulerSince`, a public legitimacy target, and a lookup of a polity's events.
- **Sixth pass** (a parallel agent, merged with M11):
  - **Map:** a Wars mode: polities muted at peace, attackers ringed red and defenders blue, each front marked with a line from the nearest attacking settlement, recent conquests, tribute lines between capitals; a selected war rings both sides in any mode.
  - **War section** in the settlement panel (war, side, cause, score, battles, deaths, front, levy, weariness, tribute, general; recent battles here), a **Wars tab** (going on and recently ended; a detail view with sides, strength, generals and the war's chronicle), and war, truce, tribute and enmity in the polity view. The Technology tab became "Tech" to fit seven tabs.
  - **History:** wars going on, battle deaths, battles and conquests per year, and a per-settlement war strip.
  - **Viewer check:** 151 checks (`ViewerCheckWars.cs`); it runs on until wars are going on.
  - **Core requests:** a public tribute-is-active test, enmity and truce lookups (the viewer decodes the keys itself), the settlement each attack is launched from.
- **Seventh pass** (a parallel agent, built against the M11 skeleton and merged with M11):
  - **Map:** a Trade mode (links by trade level, roads in their commodity's colour, bandit danger dashed red, pacts and embargoes on border links, market towns, deposits under every site) and a Resources mode (settlements by supply shortfall).
  - **Trade section** in the settlement panel (merchants, market, inequality, each commodity's stock, supply, price and supplier, each link's trade, road and danger, contacts) and a **Trade tab** (commodities, top markets, roads, accords, merchant notables); merchants grouped among notables.
  - **History:** trade value, roads and market towns, salt and metal supply, banditry, and a per-settlement market strip.
  - **Viewer check:** 178 checks (`ViewerCheckTrade.cs`), including the new technology formula (metal and salt supply).
  - **Core requests:** a public shortfall helper, an event lookup by id, who trades with whom beyond the main supplier.
- **Ninth pass** (a parallel agent, built against the M13 skeleton, then against the merged Core):
  - **Player tab:** influence, the storyteller (mode, pool, what it is considering), the scenario (picker, start, `Describe`, score and progress), the lever palette by group, and a plan editor: target from the map (two clicks for a pass) or the open character, strength, years, reach and the lever's own fields, with live cost, check and reason, reach rings on the map and the forecast; Act applies between steps.
  - **Interventions:** yours and the storyteller's with cost, span and their consequence report; events open Why?. Map badges while in force; closed passes drawn; the map rebuilds when a pass opens.
  - **Your hand:** a toggle that tells interventions in the player's voice, marks events that trace back to one and names it in Why?.
  - **History:** influence and the storyteller's pool, interventions per year by group, deaths from your interventions, scenario score and progress.
  - **Viewer check:** 286 checks (`ViewerCheckPlayer.cs`): the plan editor against Core for every lever, acting through the viewer against `Apply` on a twin world, storyteller and scenario twins, passes opened and closed, viewing never changes the hash.

### 6.20 M9: Polities (complete, first pass)

- **What exists:**
  - `Core/Simulation/Polity.cs`: `Polity` (government, capital, members, ruler, dynasty, treasury, granary, legitimacy and its terms, laws) in `World.Polities`, and `PolitySystem.Step`, run each spring after technology: upkeep (capital, succession, theocracy leadership, dissolution), formation (strong notables, joining), secession and coups, then taxes, laws and legitimacy.
  - `Settlement.PolityId`; `CharacterRole.Ruler` and `Profiles.Ruler`; `WorldEvent.Polity`.
  - Hooks: colonies (`Links.Found`), granary relief after the temple's, the riot threshold, suppression, the tax and conscription burden in grievance, defense aid and conscription (`Economy.Defense`), the official faith's spread (`IdeaSystem`) and persecution (`ReligionSystem`), rulers' standing in `StepNotables`. `SimParams.PolitiesEnabled` turns it all off for comparisons.
  - Chronicle: PolityFounded, PolityJoined, Secession, Succession, Coup, Law and PolityEnded, with causes (the founder's riot or ordination, the colony's founding, recent raids for unions, riots and famines for secessions, the coup leader's riot, the predecessor's death for a succession, the famine or raid behind a law).
  - Story: polity names from the first capital and the government ("the chiefdom of Ulby", "the kingdom of Loranros" from 4 members, "the Beldun league", "the holy realm of Istir"); text, timeline scores and summaries for the new events; rulers' biographies. `civsim run` lists the largest polities.
- **Tests:** 525 checks, all passing (21 new): a colony and its parent form a council; taxes, the court and the treasury; granary relief; order, suppression and aid (only when the treasury can pay); independents unaffected; secession and dissolution; over 200 years polities form and are joined, heirs belong to the house, membership is consistent, rulers live in their capitals and never lead riots, and runs are deterministic. Three older tests now treat crowned rebels as rebels for the riots they led before taking power.
- **Balance (60 worlds × 300 years, vs 6.19):** famines 1.55 (1.61), riots 0.69 (0.70), raids 7.73 (7.80), famine dispersion 4.00 (4.07), world population 1.41× (1.41×), riots ending in suppression 41% (37%), living notables 66.9 (62.5).
- **Polity probe (12 worlds × 300 years):** about 20 polities founded, 55 joinings, 20 secessions, 0.2 coups, 52 successions and 69 law changes per world. At year 300: 17.8 polities standing (4.3 chiefdoms, 8.8 councils, 4.7 theocracies), 3.0 members on average (largest 14), 79% of settlements in a polity, mean legitimacy 0.47. With polities off, the same 12 worlds have riots 0.57 and famines 1.28; with them on, 0.53 and 1.19: states relieve famine and keep order a little.
- **Known gaps:**
  - No war, conquest or merging of polities (D66); many polities stay small.
  - Coups are rare (legitimacy rarely falls below 0.4).
  - Rulers don't make choices: laws follow conditions; there is no policy AI or character-driven decisions.
  - The viewer shows rulers but not polities (borders, panels).
- Reference hashes: 6.7 setup `d5920da843e0dc66`, groups reference world `ef0cd3cf7ae746d9`; both identical under Mono and .NET.

### 6.21 M10: War and conquest (complete, first pass)

- **What exists:**
  - `Core/Simulation/War.cs`: `War` (sides, cause, score, battles, conquests, deaths, generals, front, outcome) in `World.Wars`, with `World.Enmity` and `World.Truces`; `WarSystem.Step` each spring after polities (tribute, enmity fading, weariness, declarations) and `WarSystem.Campaign` every season (weariness, peace, levies, the front, battles, conquest).
  - `Polity.AtWar`, tribute owed (`TributeTo`, `TributeUntil`); `Settlement.Levy` and `WarBurden`; `CharacterRole.General` and `Profiles.General`; `WorldEvent.War`. Generals count as strong rebels for coups and secessions. `SimParams.WarEnabled` turns war off.
  - Hooks: levies cut farm labor (`Economy.Produce`), war weariness in grievance, generals' standing in `StepNotables`, `PolitySystem.Transfer`/`Release` for conquest, `Links.MovePeople` for refugees, the conquest formative event in cohort history. Successions now wait for room under the notable budget.
  - Chronicle: WarDeclared (cites the famine, rivalry or last war behind it), Battle (cites the declaration or the previous battle; deaths; the winning general), Conquest (cites the battle; sack details), Peace (cites the last event; tribute terms), General, and PolityEnded "conquered". Story: war names ("the war of the Beldun league against the holy realm of Peloby"), text, timeline scores and summaries (wars, battles with their dead, conquests), generals' biographies. `civsim run` prints a war line.
- **Tests:** 540 checks, all passing (15 new): soldiers, levies and technology in strength; levied farmers don't harvest; over 200 years polities go to war, battles take settlements, every ended war has its peace, one war per polity at a time, the conquered remember the conquest, conquests cite their battle, absorbed polities keep no members, generals rise, tribute goes to another polity, and runs are deterministic.
- **Balance (60 worlds × 300 years, vs 6.20):** famines 1.52 (1.55), riots 0.66 (0.69), raids 7.74 (7.73), famine dispersion 4.07 (4.00), world population 1.43× (1.41×), riots ending in suppression 40% (41%), living notables 69.9 (66.9).
- **War probe (12 worlds × 300 years, war on vs off):** 24.8 wars per world lasting 3.1 years on average, 152 battles, 16.5 settlements conquered, 8.8 polities absorbed, 62.7 generals; outcomes: 8.8 conquests, 5.9 tribute, 8.3 white peace. Polities standing at year 300: 7.2 (17.8 without war), averaging 7.3 members (3.0), the largest 45 (14). Riots 0.51 (0.53), famines 1.14 (1.19), population 1.51× (1.50×).
- **Known gaps:**
  - Wars are light on lives (about 2% of deaths); sieges, starvation of besieged towns and plague in armies would make them heavier.
  - Only polities fight; independent settlements are absorbed by rule (D61), never conquered.
  - The front is one settlement a season; there are no armies on the map, alliances, or multi-party wars.
  - Large empires don't yet fragment much beyond secession; succession crises don't split realms.
  - The seed-7 reference world sees no war in its first 100 years, so its hash is unchanged; the groups reference world covers war.
- Reference hashes: 6.7 setup `d5920da843e0dc66`, groups reference world `7c342abc03f4b216`; both identical under Mono and .NET.

### 6.22 M11: Trade (complete, first pass)

- **What exists:**
  - `Core/Simulation/Trade.cs`: `Commodity` and `Commodities` (salt, copper, tin, iron, fine goods), `TradeAccord` (pacts and embargoes, `World.Accords`), and `TradeSystem`: deposits (`Site.Deposits`), production at harvest, consumption, supply and prices each spring, `Exchange` (commodities along a link or a caravan's path), capacity, open borders, tolls, merchants' cut, then each spring market towns, merchant notables, inequality, accords, monopolies and shortages; trade as a cause of war and pacts as a brake.
  - `Core/Simulation/Routes.cs` (the core agent's): `TradeRoute` per edge (`World.Routes`: value, level, road, danger, caravans) and `RouteSystem` (access, losses, seasons and weather; each spring roads, bandits and caravans). Parameters in `SimParams.Routes.cs`; `SimParams.RoutesEnabled` and `TradeEnabled` switch it off.
  - Merchants: `Economy.Merchant` (a fourth occupation), `CharacterRole.Merchant`, `Profiles.Merchant`, merchant houses (`House.Merchant`); a merchant can lead a council. Polities: `Polity.Tolls`, `Monopoly`, `TollYear`.
  - Hooks: metals and salt in `TechSystem.Recompute`, deposits in `Economy.Produce`, merchants in `ShiftOccupations`, flows in `Links.Trade` (war and embargo close links), market towns in migration, inequality in grievance, luxuries in legitimacy, tolls in laws, trade in war declarations, link trade and caravan contacts in idea and technique spread.
  - Chronicle: MarketTown, MarketLost, Merchant, Route, RouteLost, Caravan, Banditry, TradePact, Embargo, Shortage, and monopoly laws; story text ("the salt road from Velmor to Ulby", "Salt ran short in Osston: 20% of need met, once supplied by Beldun"), timeline scores and summaries; merchants' biographies; `civsim run` prints a trade line.
- **Tests:** 622 checks, all passing (35 new in `TradeTests.cs` and `RouteTests.cs`): prices, metal and salt supply, conserving exchange; seasons, roads, danger, escorts, caravans on paths of two or more links; over 250 years merchants, market towns, merchant notables in market towns, pacts and embargoes (none between polities at war; an embargo closes the border), tolls, shortages with causes, trade wars, names in every trade sentence, determinism. Older tests: the aging-only test turns trade off; the transport-loss test turns bandits off; "both beliefs and customs appear" checks a few small worlds; "rulers never lead riots" compares event order, not season.
- **Balance (60 worlds × 300 years, vs 6.21):** famines 1.32 (1.52), riots 0.64 (0.66), raids 7.90 (7.74), plague 1.51 (1.51), famine dispersion 4.09 (4.07), world population 1.46× (1.43×), riots ending in suppression 40% (40%), living notables 78.2 (69.9); food moved between settlements 7.0% of the harvest (about 6%).
- **Trade probe (12 worlds × 300 years, on vs off):** merchants 2.3% of labor; commodity trade 6.9% of the harvest's value; supply where wanted: salt 0.65, copper 0.61, tin 0.40, iron 0.66, fine goods 0.54. At year 300: 10.3 market towns, 7.7 merchant notables, 4.6 pacts, 27.8 roads; in 300 years 75 merchants rose, 23 pact and 9 embargo events, 142 shortages, 121 first caravans, 83 banditry events. Wars 21.8 (28.3 off), 4.7 of them over trade; famines 0.96 (1.16), riots 0.46 (0.52). With routes off: famines 0.96, riots 0.48, wars 21.1.
- **Known gaps:**
  - Prices are local and moves pairwise; there is no regional price level or speculation, and merchants hold no stocks of their own.
  - Embargoes are rare and short; there are no blockades in war, and tribute isn't paid in commodities.
  - Shortages are frequent in the chronicle (about two per settlement in 300 years), mostly tin for bronze.
  - Iron is wanted in few places (iron working is rare by year 300).
  - The fine-goods price cap (75 food a unit) is high; the trade value scale wants a look.
- Reference hashes: 6.7 setup `1440726097b22287`, groups reference world `5012304cb5f5a539`; both identical under Mono and .NET.

### 6.23 M12: Character AI (complete, first pass)

- **What exists:**
  - `Core/Characters/Mind.cs`: needs (`Need`), ambitions (`AmbitionKind`), the 20 actions (`ActionKind`, `ActionDef` with personality, trait, ambition and need weights, risk and mood bias; `Actions.All`), grudges (`Grudge`, `GrudgeTarget`), ties (`Relation`, `Bond` flags). `Character` gains needs, mood, wealth, ambition (kind, target, since, progress, outcome, event), grudges, relations, patron, spouse, clients and decisions.
  - `Core/Simulation/MindSystem.cs` (main session), each spring after technology: grudges from last year's chronicle and the backstory, fading; income; needs and mood; ambitions taken up, pursued and ended; then `RelationSystem.Step`; then the decision budget (D80). Parameters in `SimParams.Mind.cs`; `MindEnabled` switches it off.
  - `Core/Simulation/CharacterActions.cs` (actions agent): `ActionSystem.Evaluate` (no state change, no RNG) and `Apply` (five draws, a Decision event, effects) for every action, and `Decay` of the pressures. Parameters in `SimParams.Actions.cs`; `ActionsOff` masks actions for tests and tuning.
  - `Core/Simulation/Relations.cs` (relations agent): lazy ties, opinions, friends and rivals, kin and marriage, feuds, patrons, favours and betrayal (D83). Parameters in `SimParams.Relations.cs`; `RelationsEnabled`.
  - Pressure fields read by the existing systems: `Polity.CoupPlot`, `Plotter`, `PlotEvent` (coups), `WarUrge` (declarations), `LawUrge` (laws), `Support` (legitimacy); `Settlement.Agitation` (grievance), `PreachIdea`/`PreachStrength` (idea exposure), `Zeal` (persecution).
  - Chronicle: `Ambition`, `Decision` (Action, Reason), `Bond`, `Assassination`; `WorldEvent.OtherCharacter`. Story (story agent): `Core/Story/Arcs.cs` (ambitions in a life, goal phrases, reasons, verdicts); sentences for every action, reason and outcome; timeline scores (an assassination or a plot that became a coup scores high, routine decisions low); a Motive line in Why?; biographies with Rise, The goal, The struggle, The outcome, Fate, Legacy and Verdict for the ambitious, and a Ties section for everyone; `StoryIndex.AsOther`.
  - Also fixed: houses are forgotten each spring everywhere (they were only pruned when someone in the town ended, and notables can now move away); a caravan no longer reaches a direct neighbour behind a closed border by a longer path.
- **Tests:** 2,469 checks, all passing (new: `MindTests.cs` 5 tests, `ActionTests.cs` 5, `RelationTests.cs` 8, `ArcTests.cs` 6): needs, mood and wealth in range; grudges from conquest, renewal, cap and fading; ambitions end citing their start, one at a time; fit follows personality, ambition, needs and mood; reasons; the budget; every action impossible without its situation and possible with it, Evaluate changes nothing; plots make coups likelier and are cited; urging raises war rates; preaching raises a belief's share; assassination kills and is cited by the death; defection moves a character consistently; lazy ties, hysteresis, marriage, feuds, patrons both ways; sentences for every action and outcome with names and no ids; arcs in order; story code leaves the hash unchanged; determinism. Older tests: the heir test compares where the heir rose; the embargo check tries up to three worlds; one biography-shape test turns ambitions off.
- **Balance (60 worlds × 300 years, vs 6.22):** famines 1.26 (1.32), riots 0.63 (0.64), raids 7.87 (7.90), plague 1.51 (1.51), famine dispersion 3.95 (4.09), world population 1.49× (1.46×), riots ending in suppression 41% (40%), living notables 82.0 (78.2).
- **Mind probe (12 worlds × 300 years, on vs off):** wars 26.2 (21.2; 19.1 with the mind on but no decisions), coups 1.0 (0.8), laws 97 (82), famines 0.90 (0.97), riots 0.48 (0.46). Needs met: safety 0.81, wealth 0.52, status 0.80, belonging 0.60. Per world: 3,094 decisions (invest 612, fund the temple 597, alms 478, marry 318, hoard 302, preach 149, urge war 97, raids 94, back the ruler 84, seek power 70, stir unrest 69, persecute 61, defect 54, recruit 28, convert 25, assassinate 23, push a law 23, plot 5, lead settlers 4, found a faith 2); 809 ambition, 269 Bond and 23 assassination events. Run time 5.3 s per world against 4.4 s off; the mind itself is about 0.3 s, the rest is busier worlds.
- **Known gaps:**
  - Economic actions dominate the budget; plots, settlers and new faiths are rare.
  - Revenge ambitions are rare (about 4 per world): most grudges are against raider bands, which can't be avenged.
  - Rulers' laws, wars and taxes are still driven by conditions; notables only press on them.
  - Personal fortunes don't pass to heirs, and there is no wealth from office beyond income.
  - The chronicle grows by about 4,000 events per world in 300 years.
- Reference hashes: 6.7 setup `46c0808d4672ceed`, groups reference world `741e4fe41142a8eb`; both identical under Mono and .NET.

### 6.24 M13: Player agency and the notable budget (complete, first pass)

- **What exists:**
  - `Core/Player/Intervention.cs`: `LeverKind` (16), `LeverDef`, `InterventionPlan` (lever, target settlement, link end or character, strength, years, reach, and the vision's ambition, the whisper's target, the idea, the commodity), `Intervention`, `Forecast`, `StorytellerMode`, `PlayerState` (`World.Player`: influence, interventions, storyteller, scenario).
  - `Core/Player/PlayerSystem.cs` (main session): the lever table, `Cost`, `Check` (with a reason), `Reach`, `Preview`, `Apply` (pays, writes the `Intervention` event, starts the lever), `ByEvent`, and `Step`, run first in every season: in spring influence returns, then the storyteller and the scenario; every season levers in force set their hooks and those past their span end. Parameters in `SimParams.Player.cs`.
  - `Core/Player/PeopleLevers.cs` (main session): visions (`MindSystem.StartAmbition`, factored out of M12's take-up), whispers (a grudge and, against a person, a soured opinion), inspirations (an idea and preaching it, or a new faith via `IdeaSystem.Found`), raising someone (a rebel's profile from the largest adult cohort, under the notable budget).
  - `Core/Player/Levers.cs` (levers agent): the twelve environment levers, how they combine, `Closed` for cut passes, `FamineCause` (a famine cites the dry-climate hook, else the latest drought, harsh winter, flood or soil exhaustion that touched the place within 6 seasons), and the forecast (each touched settlement run forward on 48 fixed climate paths with and without the lever, with trade from neighbours). Parameters in `SimParams.Levers.cs`.
  - `Core/Player/Scenarios.cs` and `Storyteller.cs` (scenarios agent): the seven scenarios (D90) with targets, outcomes, score history and `Describe`; the storyteller's three modes (D88) with `Plan` for previews. Parameters in `SimParams.Scenarios.cs`.
  - `Core/Story` (story agent): `EventText.Intervention.cs` (every lever in the natural and the player voice), `Consequences` (reports, the world-wide `Hand`, `Roots`/`TracesTo`, forecast text), Why? with a player view, timeline scores and marks, biographies that tell visions, whispers and rises.
  - `Core/Simulation/NotableBudget.cs` (budget agent): `Why`/`Allow` (pure), `Admitted`, `Step`, and the `NotableLedger` (`World.Budget`, hashed). Every promotion site calls it. Parameters in `SimParams.Budget.cs`.
  - Hooks in the loop: `Settlement.PlayerClimate`, `PlagueEase`, `PlayerHazard` (each with the event it cites), `TradeSystem.Open` refuses closed passes, `World.EdgesChanged` after a pass opens.
- **Lever numbers:** drought or good years shift the harvest climate by 0.5 + 2.0 × strength z (each ring of reach 0.6 of the one inside; a strong drought cuts harvests to about 0.6, good years raise them 1.5-1.9×); a harsh winter adds 0.2-1% deaths each winter and a late frost; a flood spoils up to 60% of stores, drowns up to 0.6% and leaves silt; a plague's severity is 0.1 + 0.4 × strength, a season later and weaker at each ring; easing spares 25-80% of plague deaths; soil moves 0.05-0.3; an opened pass is a real link within 2 links or 2 map units; a closed pass stops trade and caravans across it for its span.
- **Forecast against outcome (24 worlds each):** famine chance at the target: drought strength 1 for 3 years +0.38 actual / +0.39 forecast, flood +0.21 / +0.26, soil exhaustion +0.08 / +0.05; deaths: drought 612 / 501, flood 219 / 221, harsh winter 321 / 271, plague 3,249 / 3,272.
- **Notable budget probe (12 worlds × 300 years, caps on vs off):** default worlds unchanged (77 living, 694 vs 690 rises); 200 settlements: busiest year 65 rises (102 off); a storm world (scarce land) 41% fewer riot leaders, high priests and prophets unchanged, 23% faster.
- **Tests:** 3,225 checks, all passing (new: `PlayerTests.cs` 5 tests, `LeverTests.cs` 10, `ScenarioTests.cs` 5, `ConsequenceTests.cs` 9, `BudgetTests.cs` 8): costs, checks and refusals that change nothing; every lever's effect against a twin world and its causal trail; hooks cleared; combinations; forecasts against outcomes; scenarios won and lost in constructed situations; storyteller modes plan the intended kinds within their pool; every lever in both voices with no ids, the natural voice never naming the player; reports, Why? and timelines; a real drought's famines found by its report and Why?; budget priorities, quotas and storms; determinism; a world without interventions is unchanged.
- **Balance (60 worlds × 300 years, no interventions, vs 6.23):** famines 1.26 (1.26), riots 0.62 (0.63), raids 7.88 (7.87), plague 1.51 (1.51), famine dispersion 3.98 (3.95), world population 1.50× (1.49×), riots ending in suppression 40% (41%), living notables 81.8 (82.0), riot leaders over the runs 5,103 (5,277; the storm caps). Before the budget merged, the report was identical to 6.23 line for line.
- **Known gaps:**
  - The player acts only between steps; there are no delayed or conditional levers (a prophecy, a curse on a house).
  - No levers on polities or wars directly; geography beyond passes (rivers, coasts) doesn't exist.
  - The storyteller's rules are simple and its Drama mode is mild (about 4 interventions in 30 years).
  - Forecasts leave out relief from temples and polities, migration and other interventions still to come.
  - Over budget, notables are refused rather than faded early.
- Reference hashes: 6.7 setup `882afc2e42dd3961`, groups reference world `4af9b4f10406cb10`; both identical under Mono and .NET.

### 6.25 M14: Saves, data packs, more levers and a playtester (complete, first pass)

- **What exists:**
  - `Core/Data/Json.cs` and `ObjectJson.cs` (main session): an ordered JSON value that keeps numbers as text (doubles written "R", so they round-trip bit for bit), and reflection over public fields in ordinal order for parameters.
  - `Core/Save/SaveGame.cs` (main session): `SaveGame` (D93) with `Of`, `Write`, `Parse`, `Cut`, and `Replay` (`Begin`, `Load`, `To`, `Rewind`, `Do`). `PlayerSystem` logs every player choice (`PlayerAction`). The CLI's `SaveCommands.cs`; the viewer's Saves section (Save, Load, a "rewind to year" slider), which refills its history charts by replaying.
  - `Core/Data/DataPack.cs` (data agent): `Write`, `Apply`, `Check`, `Resolve`, `Params`, `Reset`, `Builtin`, `Current`, and `DataPackException` listing every error (D95). `data/builtin.json` (1,186 lines, regenerated by `civsim data export` and checked by a test) and `data/example-mod.json` ("Hard Soil", a partial pack). `Sim.Cli/DataCommands.cs`: `data export`, `data check` (the changes from the built-ins), `--data` on run, batch, people and analyze.
  - `Core/Player/RealmLevers.cs` and `FateLevers.cs` (levers agent): the seven levers (D96, D97), their forecasts (a chance of war or of the prophecy coming true, `Forecast.Chance`) and texts in both voices; fate state on the intervention (`Intervention.Fate.cs`); parameters in `SimParams.Levers2.cs`. The storyteller's Chaos uses them and Drama has an old-enemies incident rule. One hook: `WarSystem.Declare` cites a recent incident.
  - `Sim.Cli/Play*.cs` (playtest agent): `civsim play` (D98) with `--scenario`, `--strategy`, `--seeds`, `--twins`, `--tuned off|on|both` and `--probe`.
  - Plan targets for realms (`Polity`, `OtherPolity`) and houses (`House`), with condition, sign and follow-up fields; `Reach` and checks refuse unset targets without throwing. `PlayerSystem.HouseSeat` finds a living founder's house.
- **Saves:** a world run 80 years, saved, loaded and run 20 more reaches the hash of a direct 100-year run; a rewind to year 50 and a load match; a modded world saves its pack and loads in a fresh process; a save without its pack is refused by the hash check.
- **Playtest (24 seeds, wins with no player / greedy, before the levers merged):** before tuning flame 67/75, unite 0/0, dark age 100/100, city 4/38, peace 71/79, dynasty 62/62, feed 25/38; after unite 12/8, dark age 50/58, city 8/54, peace 29/33, dynasty 23/31, feed 12/29. With the new levers (8 seeds) none dominates: the best payoffs per 100 influence are standing orders +0.38, omens +0.35 and incidents +0.24, the worst whispers −0.26. Drama intervenes 12 times in 30 years (was 8, nearly all whispers) and now uses droughts, whispers and visions.
- **Tests:** 3,636 checks, all passing (new: `SaveTests.cs` 5 tests, `DataTests.cs` 8, `Lever2Tests.cs` 12): JSON round trips of awkward doubles; saves replayed, cut, refused; packs validated case by case, partial packs, identical hashes with the built-in pack over 100 years, modded saves; every new lever's effect against a twin, its causal trail and both voices; unset plans refused; determinism.
- **Balance (60 worlds × 300 years, no interventions):** the analyze report is identical to 6.24 line for line; everything M14 adds acts only through the player, the storyteller or a data pack.
- **Known gaps:**
  - Loading and rewinding replay every season from the start; snapshots would make them fast.
  - Data packs can't add or remove entries yet, and rules stay in code.
  - The viewer's plan editor can aim the new levers but has no controls for a condition, an omen's sign or a standing order's follow-up.
  - No dark age is decided by noise (no technique is ever lost world-wide), Dynasty can't be played in about half the worlds, and Peace and Feed lack strong levers.
  - Forecasts undercount deaths from exhausting soil (about 6×) and drought (about 1.7×), and overstate the famine good years avert (about 45%).
- Reference hashes unchanged: 6.7 setup `882afc2e42dd3961`, groups reference world `4af9b4f10406cb10`; both identical under Mono and .NET.

### 6.26 M15: Viewer controls for fate, and forecast accuracy (complete, first pass)

- **Viewer, eleventh pass** (viewer agent): `ViewerUIFate.cs` (a condition dropdown for prophecies and standing orders, an ill-omen toggle, a follow-up editor for standing orders with its prepaid cost beside the holding fee, and fate state in the interventions list: a prophecy's seer and outcome, a curse's misfortunes and deaths, an order waiting, fired or lapsed); `ViewerUIData.cs` (a data-pack picker over `data/*.json` or a typed path, the pack in force and its comment, a reset to the built-in definitions; a bad pack changes nothing and shows its errors); the forecast line shows `Forecast.Chance` and the chance without the lever. `ViewerApp` keeps one pack in force for the world and its background tasks. 319 viewer checks (`ViewerCheckFate.cs`: every new field against Core, acting through the viewer against `PlayerSystem.Apply` on a twin, packs, saves carrying them, refusals).
- **Forecasts** (forecast agent; D101): `Levers.cs`, `RealmLevers.cs` and `FateLevers.cs` forecasts rewritten; `ForecastFields.cs` (`ChanceWithout`); parameters in `SimParams.Forecast.cs` (`ForecastNeighbours`, `ForecastPayment`, `ForecastRelief`, `ForecastPeople` off, `LeverForecastSoilYears` 5, `FateMinRecordYears` 10, `FateGrowthSpread`, `FateGrowthFloor`); `civsim play --forecast N` (each trial a lever in a fresh world against its twin, checking the preview is pure).
- **Forecast deaths against twins (24 seeds, random targets; M14 → M15 vs observed):** drought 393 → 504 vs 599 (±130); good years −42 → −59 vs −62; harsh winter 467 → 487 vs 503; flood 228 → 248 vs 219; exhausting soil 186 → 390 vs 379; enriching soil −16 → −60 vs −147 (±74); plague and easing unchanged and close. Hungry targets (32 seeds): drought 1,058 vs 800, exhausting soil 794 vs 567. An incident's chance of war 0.111 vs 0.156 (0.104 without it); an ill omen's coup 0.011 vs 0.011 (was 0.049 vs 0); a disputed succession 0.211 vs 0.162. Previews moved the world's hash 0 times in 2,585 trials.
- **Tests:** 3,668 checks, all passing; NUnit 165 (new: `ForecastTests.cs` 6 tests: purity, drought, weather, soil, incidents and fate against twins over several seeds).
- **Known gaps:**
  - On the hungriest towns drought and soil exhaustion are now forecast 1.3-1.4× high; the forecast leaves out raids, migrants and other towns buying from the same neighbours.
  - A ruler's fall is forecast about 30% low; the war base rate swings between samples; curses are too rare to judge.
  - The pack picker has no file dialog; a partial pack must say `"base": "builtin"`.
- Reference hashes unchanged: `882afc2e42dd3961`, `4af9b4f10406cb10`.

### 6.27 M16: Snapshots, data packs that add entries, and performance (complete, first pass)

- **Snapshots** (snapshot agent; D103): `Core/Save/GraphCodec.cs` (the codec, `SnapshotException`, the collection-layout reader for .NET and Mono's field names), `Core/Save/Snapshot.cs` (`Take`, `Restore`, `Clone`, `SnapshotKeeper`), `SaveGame` version 2 (`Snapshots`, `Nearest`, `Fits`, `AddSnapshots`; `Replay.Start` restores the nearest fitting one). CLI: `run --save f --snapshots K`, `load [--replay full]`, `rewind`, each saying which snapshot it used. One hook: `Promoter`'s formative memo is `[NonSerialized]` and rebuilt lazily.
- **Timings (300 years, 50 settlements):** `load` 7.5 s → 0.37 s; `rewind --year 250` 6.1 s → 0.61 s with snapshots every 25 years. A save with one snapshot is 1.4 MB (a version-1 save 153 bytes); every 25 years, 11.8 MB. Restoring takes about 0.2 s, taking one 0.23 s.
- **Data packs that add entries** (data agent; D104): `DataPack` adds, validates and installs longer tables; `Techs.All` and `Commodities.All` may be replaced whole; `CommodityKind`; `TechDef.Disabled`; World.StateHash packs known techniques 64 to a word (64 or fewer hash as before). `data/example-additions.json` ("Amber Roads": glassmaking, the watermill, the trait shrewd, amber and wool). `civsim data check` lists additions.
- **Performance** (performance agent; D106): changes in `IdeaSet`, `Cohort`, `IdeaSystem`, `MindSystem`, `Simulator`, `Links`, `Splitter`, `Promoter`, `Character` and `RunningStats`; `civsim bench` (`--scales`, `--systems on`, `bench hashes`). Seconds per simulated year over 300 years (single thread), before → after: 50 settlements 0.020 → 0.014, 100 0.043 → 0.027, 200 0.109 → 0.068, 400 0.295 → 0.158; allocation 8-16× less; `analyze` (30 seeds) 74 s → 42 s. 1,000 years at 200 settlements 366 s → 193 s; the heap after 1,000 years is 36 MB (50 settlements) to 135 MB (200).
- **Where scale breaks** (not changed, since each would change results): ideas never die, so ideas held per cohort grow from 2 (year 100) to 66 (year 1,000) at 200 settlements, and deaths, aging and births draw once per held idea, so a year at 200 settlements costs 0.04 s at year 100 and 0.44 s at year 1,000; the chronicle grows linearly (about 93 events a year at 200 settlements); living notables reach Q3's 500 only at 400 settlements and fall in very long runs (31 at 50 settlements by year 1,000). Next without changing results: cache `Settlement.Population` (about 7% of the time), light drafts for promotion candidates. Next with changes: let ideas die below a holder floor (Q-D16), draw ideas on aggregate flows, compact the chronicle.
- **Viewer:** Load restores the save's snapshot (0.46 s against 3.5 s for the played world in the check) and "Load with history" replays everything so the charts cover the whole run; the keeper takes a snapshot every 20 years while playing, so saves carry them and rewinds start from the nearest; added commodities get their own colours and appear in the deposit levers; 322 viewer checks. The Unity smoke test restores a snapshot under Mono and a snapshot written by .NET.
- **Tests:** 3,806 checks, all passing; NUnit 177 (new: `SnapshotTests.cs` 7 tests, 5 more in `DataTests.cs`).
- **Known gaps:**
  - A snapshot restores even if this build's rules changed without changing fields; only a full replay (`--replay full`, "Load with history") shows a save no longer reproduces.
  - Rewind snapshots are full copies (about 1 MB each); no deltas.
  - The codec uses reflection and uninitialised objects: fine under Mono and .NET; an IL2CPP player build would need its types kept from stripping.
  - A pack that changes counts must stay installed while its worlds run; nothing guards against swapping it under a live world.
  - Added commodities never add to a court's splendour, and an added staple doesn't preserve food as salt does; the dark-age scenario's technique mask ignores techniques past the 63rd.
  - After a fast load the history charts start at the snapshot.
- Reference hashes unchanged: `882afc2e42dd3961`, `4af9b4f10406cb10`.

### 6.28 M17: Scenarios redesigned (complete, first pass)

- **What changed** (D107-D109): `Core/Player/Scenarios.cs` gains a `Region` target kind (`ScenarioTarget.Region`: the target is the region's centre town), `ChooseRegion` and `BuildRegion`, and `RegionName` ("the lands of ..." or "the lands around ..."); `ScenarioState` gains `Region`, `RegionPolity`, `RegionKnew`, `TownKnew`, `SpanStart` and `Waiting`. New parameters: `ScenarioRegionMin` 3, `ScenarioRegionLinks` 2, `ScenarioDarkLostTechs` 1, `ScenarioDarkTownShare` 0.2, `ScenarioDynastyWaitYears` 40, `ScenarioFeedLookYears` 30; `ScenarioDarkFall` is gone. The region is fixed at the start, so a realm that later gains or loses towns doesn't change it.
- **Playtester:** the raw measures follow the regions (the dark age measure is the largest share of towns that lost a technique, plus the most techniques forgotten); the Feed, No dark age and Peace planners act only in the region and on realms near war with it.
- **Playtest (24 seeds, wins with no player / greedy):** with the old thresholds and the regions, dark age 100/100, peace 67/71, dynasty 17/42, feed 38/79; tuned, dark age 71/54, peace 33/29, feed 25/75.
- **Tests:** 3,806 checks, all passing; NUnit 177; Unity smoke test and viewer check pass (new: regions are a realm's towns or a town's neighbourhood; a war outside the region leaves the peace; forgetting in the region loses though the technique is known elsewhere; losing towns loses; famines only count in the region; A dynasty waits, picks the first ruling house, and loses if none rules in time).
- **Known gaps:**
  - No technique is ever forgotten region-wide in the playtest, so No dark age is decided by the town share; the greedy bot does worse than no player there, and in Peace barely differs from it: neither planner yet finds levers that work.
  - The viewer doesn't draw the region on the map.
- Reference hashes unchanged (scenarios only read the world): `882afc2e42dd3961`, `4af9b4f10406cb10`.

### 6.29 M18: Ideas that die, the scenarios finished, and the viewer toward a playable game (complete, first pass)

- **Ideas** (ideas agent; D111): `IdeaSystem.Spread` (the floor: `BelowFloor`, `DropHere`) and `SpreadInCohort` (crowding); new parameters `IdeaFloorShare` 0.002, `CustomRoom` 1, `CustomCrowding` 1.5 (0 turns a rule off); `Core.Tests/IdeaDeathTests.cs`. Five seed-dependent tests were adjusted to the new worlds (a riot test turns the notable budget off; One land, Provoke and two forecast tests search a few seeds or widen a tolerance).
  - Ideas per cohort at years 100 / 300 / 1,000: 50 settlements 2.4 / 10.0 / 16.0 -> 1.3 / 5.2 / 6.5; 200 settlements 2.1 / 16.1 / 66.3 -> 1.2 / 6.3 / 13.3.
  - 1,000 years at 200 settlements 169 s -> 89 s; at 50 settlements 46 s -> 15 s (best of 3 on a loaded machine).
  - Living notables at year 1,000: 31 -> 95 (50 settlements), 69 -> 325 (200); the fall in very long runs is gone (not yet explained).
  - Balance (`analyze`, 60 x 300 years): riots 0.62 -> 0.57 per settlement-century, famines 1.26 -> 1.22, movement branches 246 -> 207; ideas alive 59 -> 46 (beliefs 54 -> 41), extinct 31 -> 47, religions 4.3 -> 5.7, temples unchanged, conversions 112 -> 117, schisms 40 -> 43.
- **Planners** (planner agent; D110): `DarkAgePlanner` and `PeacePlanner` rewritten; `civsim play --diag darkage|peace|craft|war`. Twin payoffs per 100 influence are now positive for their levers (dry year +0.27, tired soil +0.26, border incident +0.21).
- **Playtest after both merges** (24 seeds, wins with no player / greedy): flame 62/62, unite 8/17, dark age 50/54, city 8/62, peace 38/46, dynasty 25/71, feed 46/62.
- **Viewer** (D112): `MapViewPlayer` gains the ScenarioRegion layer (`RegionColor`, `RegionLostColor`, `RegionTownLost`); `HistoryRecorder.Prepend`; `ViewerApp.StartBackfill`, `FinishBackfill`, `CancelBackfill` (cancelled before any pack or world change, since a pack is process-wide); `ViewerApp.UserPackFolder` and `EnsureUserPackFolder`, with "Open my packs folder" and "Refresh the list"; `Assets/link.xml`. In the check, years 0-54 fill in 1.6 s and match a full load sample for sample.
- **Tests:** 3,975 checks, all passing; NUnit 181; the Unity smoke test (Mono hashes match) and the viewer check (324 checks; the two on a war's general are skipped, as the new reference world's war has none) pass.
- **Known gaps:**
  - At 200 settlements ideas per cohort still creep up past year 600 (12.3 -> 13.3 by year 1,000): near-identical strong customs coexist.
  - The bot's margin in No dark age is small, and in Keep the flame it gains nothing; the Dynasty planner's omens and good years have negative twin payoffs.
  - `link.xml` is untested until a player is built; the project still has Unity's default company and product names.
- Reference hashes: `37c64e3c06998bc0` (loop), `42809229dbe85832` (groups), identical under Mono and .NET.

### 6.30 M19: Kleio, the first playable build (complete, first pass)

Three agents in parallel (build, game flow, guide), each in its own worktree; no Core change, so the reference hashes stand.
- **Build** (D113): `Editor/KleioBuild.cs` (`BuildMac`, `ApplySettingsBatch`, menu "CivSim/Build Kleio for macOS"; `-kleioOut <dir>`, default `Builds/Kleio.app`, ignored by git). 122 MB, about 90-110 s for a first build and 8-18 s after. `Runtime/PlayerSelfTest.cs`: in the built app, a world, 30 years, a scenario, a lever, a save, a full and a fast load matching the saved hash, the history backfill, the packs folder and the template pack: 12 of 12 pass in about 10 s. Cold start about 2.6 s to a window and 3.7 s to a drawn world. Only the Viewer scene is in the build list.
- **Game flow** (D114): `Runtime/ViewerUIMenu.cs` and ViewerApp's game section (`NewGameAsync`, `StartGame`, `LoadGame`, `Continue`, `NewestSave`, `Autosave`/`MaybeAutosave`, `LeaveGame`, `QuitGame`, `ScenarioFocus`, `ShowMenuOnStart`, `SaveFolderOverride`). After a start the Player tab opens, the scenario's town is selected, the map switches to the mode that fits, and the clock runs at a year a second with a first hint. Seed and New world moved from the top bar into the pause menu; the top bar has "Menu (Esc)". Saves are `kleio-save.json` and `kleio-autosave.json` (old `civsim-save.json` files are not read). A loaded save whose scenario already ended gets a note, not the banner. The difficulty table is `ViewerUI.NoPlayerWinPct`: redo it when the playtest is rerun. `-kleioMenuCapture <png>` captures the start screen, cards, pause menu and a forced win.
- **Guide** (D115): `Runtime/ViewerUIGuide.cs`: pages about, map, time, influence, levers, storyteller, scenarios, saving (`ShowGuide`, `HideGuide`, `ShowLeverHelp`); `LeverHints` per LeverKind; Esc closes it and ? toggles it (not while typing); the tip is remembered in PlayerPrefs `kleio.guide.tipDismissed`. `-kleioGuideCapture <png>` captures it.
- **Merge:** the Player tab's scenario picker now shows the scenario in play (a new game starts it before the choices are filled). Unity 6000.7's re-saves of the URP and project settings assets are committed once.
- **Tests:** the viewer check has 414 checks (31 guide, 59 menu), all passing; the Unity smoke test passes; the built app's self-test passes 12 of 12; Core unchanged (3,975 console checks, 181 NUnit).
- **Known gaps:**
  - Esc has not been tested with a real key press in the built app (the Menu button is the fallback).
  - (Fixed since: the autosave's hitch in an old world, 6.31; the one manual save slot and the banner of a scenario lost in its first season, 6.32.)
  - A built app kept inside the repo lists the repo's example packs (`PackFolder` walks up to `data/`); a copy elsewhere lists only the player's own folder.
  - After the 60-year warm-up many towns can be in famine at once (seen in seed 7 in autumn). Measured over 200 seeds: none has a town in famine at the start, 3 have over a quarter of towns in famine in the first autumn, none by winter; left as it is.

### 6.31 After M19: play no longer stalls while it saves

Reported as "every once in a while the game seems to freeze". Measured in the built app from a save at year 235: the only frames over 100 ms were at the rewind snapshots (every 20 years) and autosaves (every 25), 0.46-0.71 s each, twice running when both fell due. About 350 ms of each was GraphWriter's reflection.
- **Core** (D116): `GraphCompiler` compiles each type's writer on first use (the backfill worker warms them); `GraphWriter` writes to its own buffer; `Snapshot.Data` is deflated when first asked, on any thread; `SaveGame.Of` reuses a snapshot this process took of the same world, season and log. Format and saves unchanged.
- **Viewer:** `ViewerApp.MaybeAutosave` writes on a worker (`FinishAutosave`, `WaitForAutosave`); saves are written to a `.part` file that then replaces the old one; a failed autosave is retried after a year.
- **Result:** the same play, year 235 to 288: worst frame 99 ms. Snapshot copy under Unity's Mono 300-360 ms before, 46 ms after.
- **Also fixed:** forecasting "the ruler falls" at a town in no realm threw ("forecast failed: Index was out of range"); it now forecasts.
- **Tests:** 3,982 console checks, 417 viewer checks.

### 6.32 After M19: save slots

- **Files** (D117): `kleio-save-<time>.json` and `kleio-autosave-<game id>.json`; the old `kleio-save.json` and `kleio-autosave.json` are still listed, loaded and (the autosave) written on by their game.
- **Core:** `SaveGame.Game`; `SaveGame.ReadHead` reads a save up to its snapshots, for lists; a save missing its version, seed, season or hash is refused (FormatException) rather than crashing the reader.
- **Viewer:** the pause menu's Save page (New save, or replace one) and the Load lists (all saves, newest first), with Delete; replacing and deleting take a second click. `ViewerApp.SaveFiles`, `NewSavePath`, `AutosavePath`, `DeleteSave`, `GameId`. The Player tab's Save adds a save and its Load takes the newest manual one. A loaded or rewound game counts its autosaves from the year it is at.
- **Also fixed:** a scenario lost in the season it starts shows the banner (the outcome check adopts the scenario before any season runs).
- **Known gap:** going on from an early manual save of a game replaces that game's later autosave at the next one.
- **Tests:** 3,987 console checks, 184 NUnit, 436 viewer checks. `-kleioMenuCapture` also captures the Save and Load pages.

### 6.33 After M19: finding people

- **People tab filters:** town (each standing town with how many notables live there, or "Town selected on the map", which follows clicks), role, and part of a full name (ignoring case; names carry the birthplace, so "velmor" also finds people born there who moved). They combine; Clear drops them, and so does another world. While any is set the tab lists only the matches (at most 100; 40 unfiltered) and leaves out the world's ambitions and recent events.
- "Selected settlement only" is hidden on the People tab, where it never did anything. Dropdowns are dark like the other fields (their text was light on light, on the Player tab too).
- **Tests:** 452 viewer checks (8 new, each run on two worlds). `-civsimCapture` also makes `-people-town.png`.

### 6.34 After M19: the night sky look

The user chose this look from three mockups. No feature was removed; what the ten tabs and the settlement panel held is in new places.

- **Layout** (D118, `Viewer.uxml`, `ViewerUISky.cs`): a goal card, a search box and Menu at the top; on the left the nine map views and Chronicle, Your hand and Charts; the **book** (the old right panel) beside them, closed until asked for; the **inspector** (the old left panel) on the right, showing the selected town, or a person over it; the **dock** at the bottom with the clock and the timeline. Clicking a view turns an open book to the matching tab, except while a plan is being made.
- **Inspector**: population curve with its peak, food, soil and techniques bars, notables, "Lend a hand" (three levers with their cost for a town, three for a person); then folds for food and work, realm, war, trade, faith, learning and soil. Hidden when nothing is selected.
- **Timeline** (now `Runtime/Skins/SkinTimeline.cs`): world population and events of `Timeline.Significance` 2 or more (famine or plague, faiths and customs, unrest, war), the weightiest where dots would overlap; hover to read, click for Why?. An event is weighed once, when first seen.
- **Search**: names that start with the text first, then towns, realms, faiths, people; Enter opens the first, Esc clears.
- **Map**: the camera covers the window and fits the map square into the space between the cards (`MapView.FitCamera(Rect)`); glows, a sky and faint stars drawn in code; names avoid each other, the towns and the edge, and are left out where there is no room; realm names in the Realms view.
- **Look**: Jost (SIL Open Font License, `UI/Fonts/Jost-OFL.txt`). The project blends in linear colour, where translucent white turns grey, so controls use solid colours.
- **Tests:** 470 viewer checks (9 new, each run on two worlds). `-kleioMenuCapture` also makes `-game`, `-realms`, `-search`, `-lever` and `-guide`.

### 6.35 After M19: sound and motion

- **Cues** (`WorldCues.cs`, D119): which events show, how strongly and where. The six strongest of a frame send out a ring in the cue's colour; the strongest of all may sound, panned to its side of the map. Sounds keep 0.6 s apart (3 s for the same one), and above 12 seasons a second only the gravest sound.
- **Sounds** (`SoundSynth.cs`, `SoundPlayer.cs`): made on worker threads at the start, cues first. Two 96-second loops run together, a calm one and a troubled one whose volume follows the wars going on and the towns in famine. Eleven cues: hunger, plague, war, faith, unrest, growth, peace, the player's hand, won, lost, click.
- **Motion** (`MapViewMotion.cs`): glows breathe and ease between colours, rings, small lights along the busier trade routes while time runs, the selection ring settles and turns, the camera glides when a panel opens, a win ripples through every town. Panels fade and slide in (USS transitions).
- **Settings**: "Sound and motion" in the start and pause menus (music, sounds, motion; kept in PlayerPrefs); M mutes. Scripted runs (`-kleio...`, `-civsim...`) are silent and use the defaults.
- The dock's timeline now marks every declaration of war (they weighed just under its limit).
- **Tests:** 480 viewer checks. `-kleioSoundOut <folder>` on the check writes the sounds as WAV files; `-kleioMenuCapture` also makes `-hand`, `-pulses` and `-settings`.

### 6.36 After M19: skins

A skin is a whole look with its own sounds. There are three: **Atlas** (the default), **Night Sky** (6.34 and 6.35, unchanged) and **Greek Vase**. The picker is on the Settings page of the start and pause menus; it changes the skin at once with the game going on, and the choice is kept in PlayerPrefs (`kleio.skin`). `-kleioSkin <atlas|night|vase>` sets it for one scripted run. A skin only shows the world (D120): it is never in a save, and reads the world without touching it.

**State.** All three skins are complete.

**Atlas.** A page of a hand-tinted printed atlas: paper, ink and one red, Libre Caslon for names and titles and Alegreya Sans for the rest.
- The map lies in a frame lettered along the top and numbered down the side. The squares belong to the land (`AtlasMap.SquareOf`), so a town's square ("G4") stays the same in any window. `AtlasLand` paints the land and its washes on a worker (about 0.3-0.5 s at 1280 x 1280): realms, wars (faint at peace), faiths, learning and soil. Towns are blank where the land carries the colour, capitals black squares.
- On the left stand the title with the clock, the views with their key, the goal and the hand (a button for each group of levers). On the right one page: the town or person, or one of the ten pages of the book, picked by tabs, so the map never changes size. Picking another town on the map turns back to the town's page, except while a lever is being planned.
- Along the foot runs a ruler of years with the weightiest events named and a red pointer at now.
- Sounds: a lute's round in G in three-time with a recorder, 88 s; in trouble a clock, low strings and a viol; cues of plucked strings, recorder, pen, torn paper and stamp.
- `ViewerCheckAtlas.cs` checks the squares, the inks of the sheet's own rules and the tabs.

**Greek Vase.** Black glaze and fired clay, set in Josefin Sans and Cabin (OFL). The world lies in a round bowl; the band of keys round it is the timeline (`VaseRing`): in a scenario it runs from its start to its deadline, in free play from year 0 to the end of the present century, then again with room for another hundred. The bead is the present, the dots on the outer line the great events (point at one to read it, click to ask why; only the scenario's own while one is played, all of them on the Timeline page). At the left the date, the clock, the goal and the story so far, in whose place the book opens; at the right search, the town or person, the nine views and their legend; below, influence and the levers as sherds.

- Names are black on clay, so the camera clears to clay (what the check reads names against) and the black is laid over it. Names stay inside the bowl (`LabelFits`).
- There are only seven slips light enough for black names, so lands also have one of nine patterns and an outline (`VaseLand`). A realm or faith keeps its pattern while it has a town, and no two with the same slip wear the same one while a free one is left (`GreekVaseMap.Share`). Swatches in the legend show both. Towns stay black there; in the other views their hearts carry the colour.
- The sounds are plucked strings (Karplus and Strong's model), a reed pipe, a frame drum, clay and bronze, in seven-beat bars in the Dorian mode on E; 98 s loops.
- `ViewerCheckVase.cs` checks the patterns, the ring, black on every slip and that all places lie in the bowl.

**Files.** A skin named `Xyz` owns these and nothing else, so skins can be worked on side by side:

| File | What is in it | Base class |
|---|---|---|
| `Runtime/Skins/Xyz/XyzSkin.cs` | Id, name, the line under the picker, the palette (every colour C# draws with), sentences that name colours (`Words`) | `Skin`, `SkinPalette` |
| `Runtime/Skins/Xyz/XyzMap.cs` | The ground, land, frame, towns, links, capitals, realm lines; the map's shape; its own motion | `MapSkin` (and `MapLand` for coloured areas) |
| `Runtime/Skins/Xyz/XyzTimeline.cs` | The timeline: where years are, what is drawn | `SkinTimeline` |
| `Runtime/Skins/Xyz/XyzPanels.cs` | What a style sheet can't do: moving and adding elements, names on the map, the town's curve and facts, quick levers, the play mark | `SkinPanels` |
| `Runtime/Skins/Xyz/XyzSounds.cs` | The calm and troubled loops, eleven cues, levels | `SkinSounds` (instruments in `SoundSynth`) |
| `Resources/Skins/Xyz/Xyz.uss` | The colours and fonts the shared sheet asks for (`--k-...` on `.kleio-skin`), then rules of its own under `.skin-(id)` | |
| `Resources/Skins/Xyz/` | Its fonts, each with its licence | |

A new skin is one more line in `Skins.All`. Shared by all: `Viewer.uxml` (the tree and its names), `Viewer.uss` and `ViewerTheme.tss` (shapes, with no colours of their own), and the files directly in `Runtime/Skins`.

**How it works.**

- `MapView` keeps what the map means: a disc for each site, a line for each link, and the layers over them in the palette's colours. It asks the `MapSkin` for pictures (drawn in code by `DrawSprites`, on a worker), for each site's place (`At`; the vase bends the square into a circle, and picking, names, wars and trade follow), and tells it about each thing it makes (`MakeTown`, `MakeLink`, `Dress`) and shows (`ShowTown`, `ShowCapital`, `ShowRealmLine`, `Refreshed`). Scenery goes under `Root` in `Build` and follows the camera in `Place`. A `MapSkin` changes a renderer's sprite, colour or `enabled`, or gives it children, but not its transform.
- `MapLand` paints areas (a realm's land, say) on a worker and shows the newest when it is ready.
- `SkinPanels.LayOut` uses `Move`, `Put`, `Text` and `Class`, which are undone by themselves when the skin comes off. `Fit` and `MapSpace` say where the map goes. A skin's own controls call `Ui` (`TogglePlay`, `Step`, `SetSpeed`, `SelectTab`, `ClickQuickLever`, ...).
- The style sheet is put on the viewer, the guide and the panel itself (for drop-down lists). The project blends in linear colour: prefer solid colours for controls.
- **Changing** (`ViewerApp.UseSkin`): the new map's pictures are drawn on a worker; then in one frame the map is rebuilt and the panels change over, with the view, selection and open pages kept. The old skin's textures, sprites and clips are destroyed. Sounds are made on workers, one skin's at a time: the old music fades out, the new cues come after a moment and the new music some seconds later, handed to Unity a few seconds of sound per frame.

**Checks and captures.**

- The viewer check runs in the default skin, or the one after `-kleioSkin`. `ViewerCheckSkins.cs` then goes over every skin: the palette is whole and tells realms and faiths apart, the style sheet sets all that is asked for, words can be read (contrast 4.5 for text, from the sheet's `--k-` colours; rules a skin adds under `.skin-(id)` are not seen, so look at those), its sounds are whole, and 18 changes in a row leave nothing behind and nothing changed. Sounds and seams are checked for every skin. While a skin is `Unfinished`, sounds it borrows are reported as "pending"; take the line out of `XyzSkin.cs` when it is done and they fail.
  `Unity -batchmode -nographics -projectPath UnityProject -executeMethod CivSim.Editor.ViewerCheck.RunBatch -kleioSkin vase -logFile check.log` (add `-kleioSoundOut <folder>` for WAV files, a folder for each skin).
- `Kleio.app/Contents/MacOS/Kleio -kleioSkinCapture <folder>/s.png [-kleioSkins atlas,vase] [-civsimSeed 7] [-civsimYears 80] -screen-width 1600 -screen-height 1000 -logFile <folder>/log.txt` takes twelve pictures of each skin (six views, three pages of the book, the guide, settings, the start menu), then changes skins again and again with sound, and logs how long frames took and whether anything was left behind ("[Kleio skins]").
- `-kleioMenuCapture` and `-civsimCapture` take `-kleioSkin` too.
- **Tests:** the viewer check passes in all three skins (counts in the changelog). In the player a change of skin holds up one frame for about 0.1 s (the map is rebuilt), and the new music is ready about 6 s later.

### 6.37 After M19: the freeze, and what keeps it from coming back

Reported as "I was playing the game and it froze on me". macOS's own logs show the screen, not the game, stopping: the Intel display driver logged "Not Ready for Transaction Processing", no picture was shown for 48 s, and macOS then killed its display server and every app with it. Kleio's main thread was running all that time and saved behind the frozen picture. The same happened twice on 22 December, each time with Kleio open. Kleio then drew as many frames as it could without waiting for the screen, which is the likely trigger; that is inferred, not reproduced (doing so would take the desktop down). A six-minute windowed run of the paced build had 8 of the driver's "VRR_ERR" warnings, against 679 in the hour of the freeze, and no "Not Ready".

- **Pacing** (D121): vsync in every quality level and in `ViewerApp.PaceFrames`, at most 60 frames a second.
- **On a worker**, behind a note with the year reached: loading, loading with history, rewinding (`OpenAsync`, `RewindAsync`) and manual saves (`SaveAsync`); leaving a game and listing saves no longer wait for an autosave's file. A save that does not replay leaves the current world as it was.
- **Faults:** the parts of a frame are kept apart, so an error in a panel does not stop time. One in the simulation stops the clock, says so, and that world is not saved.
- **Spread out:** a season, an autosave's copy and the panels take turns in an old world; the first snapshot's compiling is done while the world is built.
- **Also fixed:** Continue, Load and New game failed while the start screen's world was being built; leaving a game for its oldest autosave could delete that autosave first.
- **Watchdog** (`Watchdog.cs`): `logs/session-<time>-<pid>.log` in the save folder, the last 10 sessions. A state line a minute, warnings and errors, and after 4 s without a frame what was being done, the seed, the season and every thread's stack. A session that did not close is named by the next. Local files only. It cannot see a frozen screen as such, only that the game was still running.
- **Soak** (`PlayerSoak.cs`): `tools/soak.sh [minutes] [seed]` builds a copy under another name and plays it without a window. It fails on a frame over 250 ms (1 s where a world is loaded or replaced), any error, a stall, or memory that does not come back.
  `-kleioSoakYears N` plays one long game instead.
- **Starting up:** a world takes 0.7-1 s to build alone, about 0.4 s more while the music is being computed, and several times longer on a busy machine. The old log line also counted the wait for the first frame; the two are now logged apart.
- **Long games:** to year 1,101 without an error or a stall; the process then held about 950 MB, and the save was 104 MB, most of it rewind snapshots.
- **Soak result:** it failed at first, mostly in worlds past year 300, from Core code on the main thread (fixed in 6.39) and a machine shared with other work. With everything merged it passes: seed 1, 7 minutes, to year 1,015, no ordinary frame over 250 ms and none over 1 s where a world is replaced (worst 528 ms, leaving a game), no errors or stalls, memory back after repeated games.
- **Tests:** 494 viewer checks; `ViewerCheck.RunStallBatch` runs the 14 new ones alone.

### 6.38 After M19: hunting a freeze in Core

The user's game froze. Core was played headless by a fuzzer to find anything that could stop, crash or poison it. **No freeze that ordinary play reaches was found in Core**; both of the user's saves load, replay to their hashes and play on. The viewer was looked at separately.

- **`civsim fuzz`** (`Sim.Cli/FuzzGame.cs`, `Fuzz.cs`): each seed is one game with random settings (scenario, 1-50 towns, influence) and one of six kinds of player, making legal plans and garbage ones. It asks for forecasts and story text, saves, loads and rewinds as it goes. Every step has a time limit (`--limit`, 60 s; a watchdog reports what was running), every season is checked (`Invariants`, and `Finite`: no NaN or infinity anywhere in the world), a loaded world must match the played one in every field, and at the end the whole log is replayed from the start and must match too. A failure prints the command that repeats it and the last actions, and exits with 1. `--minutes 60 --threads 3` soaks; `--save file` plays on from a save.
- **`civsim bench start`**: what a new game costs, and how many seeds in a row each scenario has to try.
- **Fixed:** `NormalMath.Cdf(NaN)` never returned; a plan with a huge reach or span kept forecasts busy for 20 s; a NaN strength passed the checks; forecasting "raise a leader" with no town chosen threw; people forecasts left the name out; the notables of an emptied town with no neighbour lived for ever; its prices were 0/0; damaged JSON, saves and snapshots threw errors their readers don't expect (now `FormatException` and `SnapshotException`; JSON nests at most 200 deep). The viewer keeps plans in range, so a player meets few of these.
- **Results:** the reference hashes are unchanged. Only a world where a town with no neighbour empties while notables still live there plays on differently, so saves are now version 3 and a game begun under an older version keeps the old rule (`World.OldEmptyTowns`), however it is loaded, rewound or played on. Builds from before this refuse version-3 saves.
- **Cost under Unity's Mono, run on its own** (50 towns, the user's save at years 110-170): a season 8 ms on average and 72 ms at worst, a forecast 17 ms at worst, copying the world for a save 103 ms at worst; a new game 1.3-1.6 s, though the app logged 6.4 and 11.5 s for the same two seeds. World.Create is mostly its prehistory seasons, so it has no quick saving that keeps the results.
- **Long games grow:** at year 1,060 a save with its snapshots is 167-190 MB and the fuzzer's heap 1.4 GB.
- **Tests:** `Core.Tests/FuzzTests.cs`: five short fixed-seed games and one test for each bug, each seen to fail without its fix; 4,036 console checks.

### 6.39 After M19: old worlds without the stalls

A soak of the viewer found frames of 0.25-1 s in worlds past year 300 and put them down to Core code on the main thread. Each was measured first with **`civsim bench old`** (seasons one by one, snapshot, story, saves and the dearest rewind at given years). Medians over seeds 1-3, 50 towns, before and after:

| | year 100 | year 500 | year 1,000 |
|---|---|---|---|
| Timeline, Mono | 7 → 2 ms | 85 → 13 ms | 146 → 29 ms |
| Timeline, .NET | 7 → 1 ms | 71 → 5 ms | 67 → 8 ms |
| Taking a snapshot, Mono | 35 → 18 ms | 96 → 45 ms | 142 → 69 ms |
| Taking a snapshot, .NET | 25 → 14 ms | 37 → 17 ms | 41 → 31 ms |
| Snapshots kept | 6 → 6 | 26 → 15 | 51 → 21 |
| Save, .NET | 3.8 → 3.8 MB | 30.7 → 20.4 MB | 89.5 → 42.9 MB |
| Dearest rewind, Mono | 0.5 → 0.5 s | 1.5 → 1.5 s | 2.1 → 3.4 s |
| Dearest rewind, .NET | 0.3 → 0.3 s | 0.5 → 0.7 s | 0.6 → 1.5 s |

- **Timeline:** every pick looked through every event. Events of one section and type share their diminishing factor, so each such group now keeps its best and only the group picked from is looked through again.
- **Snapshots:** four table look-ups per object became one, and the bytes are copied once instead of three times. The bytes written are the same.
- **Seasons:** not confirmed. Run alone under Mono, the longest of the 4,000 seasons of a 1,000-year game took 29 ms, garbage collections included. The same code took up to 373 ms with the machine at a load of 12, so the soak's 0.5-0.9 s is most likely the busy machine. No system stands out: springs run all the yearly ones. Some waste went (about 4%).
- **Thinning** (`SnapshotKeeper.Thin`): with the viewer's 20 years between snapshots, all are kept for the last 100 years, one in 40 years up to 300 years back, and one in 80 before that. What stays doesn't depend on when it was thinned. A loaded save's snapshots are thinned at the next one taken. `Replay.AddSnapshots` and `--snapshots K` keep all they were asked for.
- **On a worker:** `Snapshot.Take` only reads the world, so a viewer may run it on a worker while it draws, provided nothing steps or changes the world until it is done. The index of links, built when first asked for, is now published whole for this.
- **Results unchanged:** worlds, 72 timelines each and snapshot bytes match the previous build's at every century of five 1,000-year games; the reference hashes are the same, and the save format is too.
- **Known gap:** a save still grows with the length of the game (one snapshot more every 80 years, each larger).
- **Tests:** `Core.Tests/OldWorldTests.cs`: picks against the old method on 64 timelines, looks per event, bytes allocated per snapshot, snapshots on a worker, thinning, and rewinds into thinned stretches; 4,048 console checks. Costs are counted, not timed, so a busy machine can't fail them.

### 6.40 After M19: a gameplay tester

The checks and the soak find what breaks, not what puzzles, bores or misleads a player. So the game can be played from outside, and an agent plays it.

- **Remote play** (`PlayerRemote.cs`, `-kleioRemote <folder>`, `tools/play.py`): moves come as files and are answered as files; nothing listens on a network. A move is what a hand can do (pointer and key events through the panel, map clicks included), so a covered or disabled control fails as it would for a player. The world stands still between moves (`SimClock.Held`). `look` lists what is on the screen with its place, `lint` marks words cut off and controls covered, off the edge or tiny, `shot` takes a picture, and every answer ends with the state, frame times, errors, stalls and faults. A session's saves, logs and pictures are in `Builds/qa/sessions`, and the build has a name and settings of its own.
- **The agent** (`.claude/agents/gameplay-tester.md`): plays whole games as a newcomer, a goal chaser, an explorer, a breaker and for centuries. Major bugs first, performance second, experience third. It fixes what is plainly wrong, each with a test, and asks about whatever would change how the game plays. `docs/qa/LEDGER.md` keeps the open issues, the questions and the owner's answers; `docs/qa/reports/` a report for each run.
- **One gate** (`tools/check.sh`): the core's checks, NUnit, a short fuzz and the viewer check in every skin side by side, then the soak alone. `quick` leaves out NUnit, two skins and the soak.

### 6.41 The realism release (rules version 4)

A realism pass (`docs/qa/reports/2026-12-24-realism.md`) found the first 300 years mostly believable, the people least so, and old worlds not at all: one realm held everything for ever and temples vanished. The owner chose what to change.

- **Rules versions.** A world runs under the rules it was begun under (`World.Rules`, kept by the save's version), however long it is played on; what follows holds from version 4 (`World.Realism`), wording apart. So old logs still replay to the same worlds: `Core.Tests/RulesTests.cs` holds hashes and a save from before. A snapshot from a build with fewer fields still opens (`GraphReader.PlanFor`), so old saves load quickly. Defaults of existing parameters must not change: old saves store only differences.
- **Faiths' pull.** A variant or a blend takes its parents' appeal to the power 0.5 (`AppealKeep`), times its own luck. Before, nothing pulled appeal back: only faiths that spread have children, so it climbed for ever. In old worlds every faith then converted at the yearly ceiling whatever its share, none led a town, and the temples closed.
- **Who is notable** (`LocalFigures.cs`). Only the temples of realm capitals, each faith's seat and the largest tenth have a notable high priest; an ordinary priest becomes known by a deed. Before, seven notables in ten were priests. Governors hold about one in three of a realm's towns, keep order, and hold the town to the realm as far as they like its ruler. Landowners rise on good land with full stores: slightly better harvests, less equal towns. Scholars rise where writing is known: their towns invent faster, teach more easily and forget more slowly. The effects are small on purpose.
- **The lives of people** (`Offices.cs`, `Families.cs`). Office holders were drawn from the largest suitable cohort, nearly always people in their twenties; now from everyone suitable within the office's ages. Notable couples have named children: light records, already counted in their town's cohorts, who run its risks. A ruler is followed by the eldest grown child in the realm, then by others of the house, and only then by a kinsman drawn from the capital. Only births in ruling houses are events. Someone who goes back to ordinary life is still married. Reigns average about 23 years (27 before; about 14.5 in history), because nothing makes ruling itself wearing.
- **Great realms can fall** (`RealmSplits.cs`). A realm of twelve towns or more may break into two to five connected lands when its ruler dies, or in a league its leading elder. The chance grows with size, age, claimants, a weak hold, differing faiths and ways, and recent conquests; a clear heir lowers it. Passed-over children lead the parts first, then strong notables. Each takes its share of treasury and granary, and claims the whole or parts in peace for thirty years. Towns that left alone were soon taken back; lands large enough to stand are not. A separate strain from size and distance was left out: splits were enough.
- **Order keeps raiders out.** A realm keeps raiders away by its legitimacy, size, paid garrisons and how deep inside it a town lies, less so at war. Raid dead are told as a share of the town, and only the worst raids rank high.
- **How worlds begin** (`Beginnings.cs`). A few towns have long known a simple technique and taught neighbours, two or three old faiths are held, and about two small realms stand, all told as "since before memory". Most towns are still free and unlearned, so spreading still matters.
- **Reasons** (`Weighed.cs`, `Reasons.cs`). A war, breakaway, joining or famine keeps what the rules weighed, and "Why?" tells it. Only what was really weighed is kept, and it changes nothing that happens.
- **Shortages.** A good a town did not want last year was not supplied last year, so learning bronze is no longer a shortage of tin.
- **Measured on the whole** (rules 3 → 4; 16 worlds × 300 years): priests' share of notables at year 160 70% → 31%, rulers' mean age at rise 26 → 36, largest realm at year 300 38% → 34% of towns, wars 27 → 39, riots 125 → 79, famines 255 → 232, shortages 217 → 95, population 1.62m → 1.69m. In the four worlds whose temples had vanished (1,000 years), the fewest towns with a temple after year 300 went from 0-11% to 69-93%, living notables at the end from 9-21 to 72-76, and the largest realm from 97-100% to 21-41%.
- **Shifted, not rebalanced:** won with nobody playing, "Peace in our time" falls and "One land" rises (LEDGER Q17). Copper and tin still jump about twentyfold when a town learns bronze (Q18).

### 6.42 One land is held, and time stops at an ending (rules version 5)

The owner won One land less than a year before the realm was conquered by a larger one (seed 850618509, year 175).

- **The rule.** From rules 5 (`World.UniteHeld`) the realm must hold `ScenarioUniteShare` (30%) for `ScenarioUniteHoldYears` (10) in a row, all that time with no larger realm, within the same 150 years. A break starts the count again. Progress is three quarters the share, one quarter the years held. The goal card counts down ("hold for 6 more years"). Games begun before keep the old rule (`Core.Tests/Saves/v4.json`).
- **The odds** (the same 186 worlds judged by both rules, about 7 points either way): with no player 34% → 28%, with the greedy bot 46% → 39%; held for 20 years 23% and 32%. No bot win was followed by the realm's fall within 10 years, but one in five slipped below the share or lost the lead. The game's rule agreed with the measurement in all 32 worlds compared.
- **The start card** said 8% for One land, from before the realism release; now 28%, "Fair". The other cards still have the M18 numbers (LEDGER Q17).
- **An ending stops time** in the season it comes, at any speed (`SimClock.StopAtEnding`), and the banner's Play on, or Play, sets it going. One land's banner names the realm and its towns.

### 6.43 The history of games (IDEAS 7, basic version)

- **What it does.** A goal won or lost in a game is recorded as the banner shows. The start screen's History page lists the finished games, the latest first, under total wins and losses: goal, result, score, whom it was about, difficulty, year, seed and date. Free play and games left unfinished are not listed.
- **The file** (`Runtime/GameHistory.cs`): `kleio-history.json` beside the saves, apart from any of them; Core and the save format are unchanged. A damaged file is set aside, not written over.
- **Totals** by goal, each with its best score, won or lost.
- **Play again** starts a new game with the entry's goal and seed. The world is the same if the rules and data pack are, but a goal first begun later than year 60 now begins in year 60.
- **A game counts once.** The same goal of the same game ended again, after a rewind or from an earlier save, replaces its entry. Games that ended before this was built are not added when loaded.
- **Tests:** seven checks in the viewer check's menu pass (`ViewerCheck.RunMenuBatch`). `ViewerCheck.RunTradeFateBatch` checks the Trade views, the fate levers and the faith legend alone, in about a minute.

### 6.44 Collectible cards (IDEAS 1): a trial of six looks

Cards are to be collectible only: they do nothing in a game (owner, 2026-12-27). The fifteen looks are in `docs/mockups/cards.html`.

- **The trial.** "Cards (trial)" on the start screen shows six sample cards, each with an effect of its own: Paper theatre (depth), Night print (glow), Fortune card (foil), Cracked ice (shards), Ember stone (heat) and Golden age poster (a turning beam). They lean with the pointer and turn over on a click. Nothing is earned or saved yet.
- **How it is drawn.** `Runtime/CardView.cs` is a UI Toolkit element with a texture of its own, drawn by one shader (`Resources/Cards/Card.shader`), which does the perspective, the effect, the edge and the shadow. It redraws only while something moves.
- **Not done.** The pictures in `Resources/Cards` are samples exported from the mock-up by `tools/card_art.py`, names and stories included. Real cards need their words set by the game and their pictures put together from parts.
- **Tests:** two checks in the menu pass. `CardShots.Run` draws a sheet of the cards at several lights (it needs graphics).

### 6.19 M8: Technology (complete, first pass)

- **What exists:**
  - `Core/Simulation/Technology.cs`: `TechDef` and the authored list `Techs.All` (14), and `TechSystem.Step`, run each spring after religion: hardship memories, invention, spread along links, loss, soil.
  - Per settlement: known techs with when, from where and the event behind each; cached multipliers (`TechYield`, `TechCraft`, `TechSpoilage`, `TechPlague`, `TechDefense`, `TechInvention`, `TechDegrade`); hardship memories; soil (`LandBase`, `SoilQuality`, `SoilIntensity`). World: inventions, losses and the first invention of each tech.
  - Hooks: harvest and goods made (`Economy.Produce`, also the craft premium that steers jobs), raid defense, spoilage, plague mortality. New settlements inherit their founders' techs.
  - Chronicle: `TechInvented` (cites the matching hardship) and `TechLost` (cites the invention and the latest famine, plague or raid). Story text and timeline scores for both (a first invention scores by tier).
  - `civsim run` prints a technology line with each technique's reach. The state hash includes known techs and soil quality.
- **Tests:** 504 checks, all passing (20 new): effects scale the harvest; famine memory and materials raise invention rates; prerequisites gate; spread records its source; loss when too few keep a technique, prerequisites held by dependents; soil wears and recovers; a 200-year world invents, spreads, keeps prerequisites consistent, cites hardships and is deterministic.
- **Balance (60 worlds × 300 years, vs 6.17):** famines 1.61 (1.45), riots 0.70 (0.74), raids 7.80 (7.58), plague 1.51, famine dispersion 4.07 (4.12), world population 1.41× (1.23×), living notables 62.5.
- **Technology probe (8-12 worlds):** about 31 inventions and 21 losses per world in 300 years; known per settlement 1.9 / 5.1 / 8.0 after each century; soil quality median 0.77 (p10 0.66) at year 300. Over 600 years famines per settlement fall from 1.5 to 1.0 in the third century as farming techniques spread, then rise again to 1.4-1.9 as soil wears and population catches up (growth in waves, with D60 setting the level). Pottery, palisades, granaries and the plough come first (years 5-40); iron, bronze arms, sanitation and mathematics after year 200.
- **Known gaps:**
  - The list is short and fixed; no ages, no technology beyond iron.
  - The viewer doesn't show technology or soil yet.
  - Losses mostly hit tier-2 and tier-3 craft techniques in shrinking towns; no "dark age" across a region yet.
  - Literacy is a settlement average of scholarship skill; there are no scholars or schools.
- Reference hashes: 6.7 setup `870549be29b07667`, groups reference world `f5123310a150ad2b`; both identical under Mono and .NET.
---

## 7. Roadmap

Ideas not yet decided, for fun and replayability, are in [IDEAS.md](IDEAS.md).

### Phase 1: Simulation core
- [x] **M1:** RNG, stats, definitions, cohort/character, promotion sampler, tests
- [x] **M1.5:** Open the core in Unity and confirm it compiles; set up local-package reference
- [x] **M2a:** Formative history (cohort event ring buffer, backstory generation, nudges before scoring)
- [x] **M2b:** `Sim.Cli` headless runner plus first **seasonal loop** (cohort births/deaths/needs/grievance, no player input)
- [x] **M3:** Demotion rules and character lifecycle (aging, death, descendants inherit tendencies)
- [x] **M4:** Cohort splitting and merging (event-driven first, statistical later)
- [x] **M5:** Settlements, resources, and economy (cohort output model; output-equivalence test)

### Phase 2: Emergent systems (one at a time)
- [x] **M6:** Ideas system: spread through contact and trade, mutation, schisms, syncretism, conversion
- [x] **M7:** Religion as a use of ideas (temples, priests, prophets, holy sites, rivalry, crises of faith)
- [x] **M8:** Technology emergence from conditions (need, resources, literacy, contact); diffusion, loss, soil wear
- [x] **M9:** Polities, institutions, legitimacy (formation, government, rulers and houses, taxes, granaries, order, aid, laws)
- [x] **M10:** Conflict and conquest (seasonal campaigns, conquest, sack, absorption, tribute, levies, generals, weariness)
- [x] **M11:** Trade (commodities and markets, merchants and houses, market towns, roads, caravans, bandits, seasons, tolls, monopolies, pacts, embargoes, shortages, wars over trade)
- [x] **M12:** Character AI (needs and mood, grudges, ambitions, utility-based actions under a budget, lazy relationships, life arcs)

### Phase 3: Storytelling layer (build early, not last)
- [x] Chronicle with causal links (`Event.causes`)
- [x] Timeline and "why did this happen" explanations (first pass, 6.18)
- [x] Character biographies, inspect any person's history (first pass, 6.18)
- [x] Notable-character budget and promotion-storm caps (M13, D91)

### Phase 4: Player agency
- [x] Define the lever set (climate, resources, disease, geography, others): M13, 16 levers in four groups (D86)
- [x] Intervention budget / storyteller model: influence priced by subtlety, an optional storyteller (D87, D88)
- [x] Interpretable consequences (the player can tell what their action did): forecasts, consequence reports, Why? to the player's hand (D89)
- [x] Goals and scenarios (D90)
- [x] Levers on realms and levers that act later (D96, D97); a bot playtester and tuning from it (D98, D99)
- [x] Scenarios redesigned: regions, a dynasty that waits for a throne (D107-D109)
- [x] Ideas die below a floor; customs crowd each other out (D111)

### Phase 5: Unity viewer
- [x] World/map view (first pass, 6.16)
- [x] Time controls and fast-forward (first pass)
- [x] Chronicle, timeline, and character panels (UI Toolkit): first pass, with names, "Why?" explanations, biographies, a timeline tab and faiths (6.16)
- [x] Save/load, JSON-loaded definitions: M14, saves as replays with rewinding (D93, D94), data packs (D95)

### Phase 6: A playable game (Kleio)
- [x] **M19:** a Mac app named Kleio, a start screen with scenario cards, a pause menu, a win/lose banner, autosave and an in-game guide (D113-D115)
- [ ] First play sessions by a person, and fixes from them
- [ ] Windows build; IL2CPP

### Standing work
- [x] Batch-run tuning harness (distribution reports across seeds): `civsim batch` (M2b); extend metrics as systems arrive
- [ ] Keep determinism test green
- [x] Port tests to NUnit: `Core.Tests.NUnit` runs each `Test_*` as its own NUnit test (`dotnet test -c Release Core.Tests.NUnit`); the console runner stays

---

## 8. Open questions

Suggested defaults are in *italics*; they are proposals, not decisions.

### Design direction
- **Q1. Era and time span.** Prehistory to modern, or one era (e.g. bronze to medieval)? *Start with a single era to limit tech-tree and system breadth.*
- ~~**Q2. World model.**~~ Abstract graph of sites (D37), M5.
- **Q3. Scale targets.** How many settlements, how many total people, how many simultaneous characters? *~50-200 settlements, millions of people, ~500-2,000 notable characters.*
- ~~**Q4. Goal structure.**~~ Both: optional scenarios with a score, a free run without one (D90).
- **Q5. Real versus fictional world.** Real Earth, procedural fantasy-free world, or either? *Procedural.*

### Player agency
- ~~**Q6. Exact lever set.**~~ 16 levers that trigger events or shift conditions for a span (D86), 7 on realms and fate (D96, D97). Still open: geography beyond passes (rivers, coasts).
- ~~**Q7. Constraint model.**~~ Influence priced by subtlety, no cooldowns (D87).
- ~~**Q8. Rewinding.**~~ Yes: a rewind cuts the save's log and replays; playing on branches (D94).

### Simulation details
- ~~**Q-D1. Demotion and character change.**~~ Resolved: fold in the current values (D29).
- ~~**Q-D2. Demotion triggers.**~~ Resolved: standing below 0.15 for 5 years, or death (D28). Retirement and other triggers can come with roles.
- **Q-D3. Contradictory traits.** Add hard incompatibility rules between traits and extreme axis values, or leave it probabilistic?
- **Q-D4. Needs and mood.** Which needs exist (food, safety, status, belonging, meaning)? How does mood aggregate into cohort grievance? How should a character's formative backstory (e.g. a conquest by party X) turn into grievance?
- ~~**Q-D11. What riot leaders do.**~~ Resolved: movements with standing, repeat riots, and suppression by an abstract authority (D27). Real goals and actions come with character AI; suppression moves to polities.
- **Q-D12. Heir drift.** Heirs are selected as rebels on top of inheriting a rebel's personality, so houses drift toward extremes (heirs' median aggression z 1.8 vs 1.4; bounded near 2 with heritability 0.4). Keep, weaken (lower heritability or a milder heir profile), or let some heirs reject the family cause?
- **Q-D13. Movements' reach.** Partly answered in M5: movements open branches in linked settlements and riots spread grievance next door (D45). Still open: should movements outlive their leaders longer, or carry an idea once the ideas system exists?
- **Q-D14. Inequality and markets.** Each settlement has one price and no owners, so no rich and poor within it. Add wealth by occupation (artisans, soldiers, landholders) and rents, and let inequality feed grievance? (M9 adds polity taxes and a capital's court, D63.) Merchants and markets as places?
- **Q-D15. Growth.** Partly answered in M8: technology raises yields and land wears (D56-D60); population grows 1.41× in 300 years, in waves. Still open: should the map have room to keep expanding?
- **Q-D10. Formative event content.** The six event kinds and their nudge values are placeholders. Which events matter, and how strong should they be? (Tune with M2b batch runs.)
- ~~**Q-D5. Ideas representation.**~~ First pass in M6 (D48-D51): holder counts per cohort, a list per character, mutation by schism, local variants and blends.
- **Q-D16. Idea content and founders.** Ideas are abstract (a name and an axis effect). Priests and prophets now exist (D53); still open: other routes to notability (sages, merchants) and named content (deities, rites, taboos) with religion? Customs spread almost everywhere (the top customs reach 70% of people) and ideas almost never die out; is that right for customs, and should beliefs need institutions to persist? (M16: ideas never dying is now also the main cost of long runs; see 6.27.)
- ~~**Q-D6. Technology.**~~ First pass in M8 (D56): an authored list of 14 with emergent timing. Still open: how far the list should go (ages, gunpowder, industry) and whether techniques should be ideas held by people rather than by settlements.
- **Q-D7. Culture.** Is culture a first-class entity separate from faith? Does it carry its own correlation matrix and trait frequencies?
- ~~**Q-D8. Family and inheritance.**~~ Resolved for now: lazy heirs and houses (D30). Explicit children wait for relationships.
- ~~**Q-D9. Split thresholds.**~~ First values chosen (D34, D35): min cohort 50, min faction 100, min split half 500, split at 1.5× baseline spread, merge within 0.25 pooled std, checks every 10 years, at most 4 cohorts per band. Retune once beliefs and migration exist.

### Production
- **Q9. Platform and release target.** PC/Steam only, or also mobile/web?
- **Q10. Presentation and art.** Map-and-text (Dwarf Fortress/Paradox style) or illustrated? *Map-and-text keeps UI/art costs low.*
- **Q11. Team.** Solo for now? Any collaborators for art/UI?
- **Q12. Generated text.** Chronicle text from templates only, or optionally from an LLM? (Templates are deterministic and free; an LLM adds cost, variability, and platform questions.)
- **Q13. Modding.** Partly answered: data packs change names, numbers and texts (D95) and add techniques, traits and commodities (D104). Still open: rules as data (new actions, levers, scenarios).
- **Q14. Name.** Working title only for now.
- **Q15. Kinds of leader.** Long-term idea (owner, 2026-12-24): kings, presidents, dictators and others, each gaining, holding and losing power in its own way. A large change to the mechanics, so not now; disputed successions (6.41) are a base for it.

---

## 9. Risks

| Risk | Mitigation |
|---|---|
| Emergent history is noise or repeats | Batch-run distribution tuning from M2b onward; add systems one at a time |
| Scope creep ("simulate everything") | Single era, abstract map, phased roadmap |
| Player can't tell why things happened | Build chronicle and causal links early (Phase 3), not last |
| Interventions feel like random button presses | M13: forecasts before acting, consequence reports, Why? to the player's hand (D89); M14: a bot playtester measures each lever's payoff and the forecasts against outcomes (D98) |
| A data pack silently changes hashes or breaks an old save | The built-in pack gives identical hashes (tested over 100 years); a save carries its pack and the hash check refuses a mismatch (D93, D95) |
| ~~Long games load slowly (replay from the start)~~ | Addressed in M16: snapshots in the save (D103) |
| Promotion causes economy discontinuities | Output-equivalence test (written in M5; exact) |
| ~~Promotion storms during crises~~ | Addressed in M13: per-settlement and world caps, a scaled budget (D91) |
| Unity pricing or terms change | Core is engine-independent; re-check terms before shipping |
| ~~Core hasn't been compiled in Unity yet~~ | Resolved in M1.5 |

---

## 10. Changelog

| Date | Change |
|---|---|
| 2026-12-19 | Concept scoped; precedents reviewed |
| 2026-12-19 | Character/cohort data model sketched |
| 2026-12-19 | Decisions D3, D4 made (both personality forms; coarse cohorts that split on demand) |
| 2026-12-19 | Promotion sampling designed in detail |
| 2026-12-19 | Engine discussion; Unity chosen (D5); engine-independent core adopted (D6) |
| 2026-12-19 | Milestone 1 built: RNG, stats, definitions, cohort/character, promoter; 115 checks passing. Design corrections recorded in 6.3 |
| 2026-12-19 | This running document created |
| 2026-12-19 | M1.5: UnityProject/ created (6000.7.1f1, URP); Core compiles in Unity; smoke test passes; seed-2024 hash matches across Mono and .NET 10. Fixed the manifest path in 5.1 |
| 2026-12-19 | M2a: formative history implemented (D13-D15); 204 checks pass; M1 hash unchanged; history hash matches across Mono and .NET 10 |
| 2026-12-19 | M2b: seasonal loop (demography, food + safety, grievance, riots, rebel leaders) and Sim.Cli (D16-D21); .NET 10 SDK installed; 257 checks pass; loop hash matches across Mono and .NET 10; batch baseline recorded in 6.7 |
| 2026-12-19 | Startup transient fixed: equilibrium start + 60-year burn-in (D22); IsOpen sentinel bug fixed; 272 checks; new loop reference hash `8cdedf23eaf658f5` (matches Mono) |
| 2026-12-19 | Balance pass (6.8): `civsim analyze`; shared climate (D23), heavy-tailed plague and pandemics (D24), pre-modern demography (D25), rebel temperature 1.2 (D26); 285 checks; loop reference hash `004e2775f649bedd` (matches Mono) |
| 2026-12-19 | M3 (6.9): character lifecycle: aging, death, standing, movements, suppression, demotion with current values, lazy heirs and houses (D27-D30); Q-D1, Q-D2, Q-D8, Q-D11 resolved, Q-D12 opened; 309 checks; loop reference hash `f29352c24b1cd91a` (matches Mono) |
| 2026-12-19 | M4 (6.10): several cohorts per band, exact carve-out splits via the promotion sampler, movement factions, statistical 2-means split, merging with hysteresis (D31-D35); Q-D9 given first values, Q-D13 opened; 339 checks; loop hash `5b10b94a3f35529d` and groups hash `e25ef693ad59f223` (both match Mono) |
| 2026-12-19 | Balance check after M3-M4 (6.11): 60×300 and 20×1,000-year runs and a per-century drift table; balance unchanged except riots +13% (intended); no long-run drift; riots always cite a cause (D36); hashes unchanged |
| 2026-12-19 | M5 (6.12): map of sites and links, farmers/artisans/soldiers with goods as tools and wealth, trade, migration, founding and abandonment, spreading unrest (D37-D46); output-equivalence test; Q2 resolved, Q-D13 partly answered, Q-D14 and Q-D15 opened; 398 checks; loop hash `3e0bc9bdb5133adc`, groups hash `83a24dc95597819e` (both match Mono) |
| 2026-12-20 | Balance check after M5 (6.13): famine trap in materials-poor farming towns found over 1,000-year runs and fixed with a granary reserve (D47); preventive check 0.97-1.42; loop hash `727cedc09c1e11da`, groups hash `1726483257679e5f` (both match Mono) |
| 2026-12-20 | M6 (6.14): ideas system; beliefs and customs as holder counts per cohort, founded by notables, spread by contact, trade, migration and movements, with schisms, variants, blends and conversions (D48-D51); groups hash `b4ea5470f573ef1d` (matches Mono) |
| 2026-12-20 | Speed pass and NUnit port (6.15): `analyze` about 2.2x faster with byte-identical output; `Core.Tests.NUnit` |
| 2026-12-20 | Unity viewer, first pass (6.16): map, time controls, settlement, character and chronicle panels; viewer check |
| 2026-12-21 | M7 (6.17): religion; temples with tithe, relief, order and persecution; high priests and crisis prophets; holy sites and pilgrims; rivalry; crises of faith (D52-D55); loop hash `2762fd59fcfd1515`, groups hash `983465ef58f1592a` (match Mono) |
| 2026-12-21 | Storytelling layer (6.18): names, why-explanations, biographies and timelines (`civsim why`, `bio`, `timeline`), with text for M7's events |
| 2026-12-21 | Unity viewer, second pass (6.16): names, Why? panel, biographies, timeline and faiths tabs, Faith map mode |
| 2026-12-21 | M8 (6.19): technology; 14 authored techniques invented from need, resources, literacy and contact, spread along links, lost by shrinking towns; soil wear; birth check 0.96-1.41 (D56-D60); 504 checks; loop hash `870549be29b07667`, groups hash `f5123310a150ad2b` (match Mono) |
| 2026-12-21 | Unity viewer, third pass (6.18): temples, holy sites and rivalries on the map; temple panel; History charts tab; 74 viewer checks |
| 2026-12-21 | M9 (6.20): polities; chiefdoms, councils and theocracies from colonies, strong notables, union and secession; rulers, houses, succession and coups; taxes, granaries, order, aid, laws and legitimacy (D61-D66); 525 checks; loop hash `d5920da843e0dc66`, groups hash `ef0cd3cf7ae746d9` (match Mono) |
| 2026-12-21 | Unity viewer, fourth pass (6.18): Technology and Soil map modes, technology panel and tab, technology history charts; rulers among notables; 95 viewer checks |
| 2026-12-21 | M10 (6.21): war and conquest; declarations from ambition, scarcity, faith and enmity; seasonal campaigns and battles; conquest, sack, absorption and tribute; levies, generals and weariness (D67-D70); 540 checks; loop hash `d5920da843e0dc66` (unchanged), groups hash `7c342abc03f4b216` (match Mono) |
| 2026-12-21 | Unity viewer, fifth pass (6.18): Polities map mode, polity panel and tab, polity history charts; generals among notables; 119 viewer checks |
| 2026-12-21 | Unity viewer, sixth pass (6.18): Wars map mode, war section and tab, wars in the polity view, war history charts; 151 viewer checks |
| 2026-12-21 | M11 (6.22): trade; commodities and markets, merchants and merchant houses, market towns, roads, caravans, bandits and seasons (a parallel core agent), tolls, monopolies, pacts, embargoes, shortages and wars over trade (D71-D77); 622 checks; loop hash `1440726097b22287`, groups hash `5012304cb5f5a539` (both match Mono) |
| 2026-12-21 | Unity viewer, seventh pass (6.18): Trade and Resources map modes, trade section and tab, merchants among notables, trade history charts; 178 viewer checks |
| 2026-12-21 | M12 (6.23): character AI; needs, mood, wealth and grudges, ambitions, 20 utility-scored actions under a yearly budget pressing on coups, wars, laws, grievance, faith and legitimacy, lazy relationships, life arcs (D78-D84; three core agents and a viewer agent in parallel); 2,469 checks; loop hash `46c0808d4672ceed`, groups hash `741e4fe41142a8eb` (both match Mono) |
| 2026-12-21 | Unity viewer, eighth pass (6.18): mind and relationships in the character panel, People map mode and tab, character history charts; 226 viewer checks |
| 2026-12-21 | M13 (6.24): player agency; the player as an unseen force with 16 levers, influence priced by subtlety, forecasts, consequence reports and Why? to the player's hand, a storyteller, seven scenarios; the notable budget and promotion-storm caps (D85-D92; five agents in parallel); 3,225 checks; loop hash `882afc2e42dd3961`, groups hash `4af9b4f10406cb10` (both match Mono) |
| 2026-12-21 | Unity viewer, ninth pass (6.18): Player tab, plan editor, interventions and consequences, your-hand view, closed and opened passes, player history charts; 286 viewer checks |
| 2026-12-22 | M14 (6.25): saves as replays, rewinding and branching, JSON data packs and partial packs, 7 levers on realms and fate, a bot playtester and tuning from it (D93-D100; three agents in parallel); Q8 resolved, Q6 and Q13 partly answered; 3,636 checks; loop hash `882afc2e42dd3961`, groups hash `4af9b4f10406cb10` (unchanged, match Mono) |
| 2026-12-22 | Unity viewer, tenth pass (6.25): Save, Load and Rewind, realm and house targets, Realms and Fate lever groups; 293 viewer checks |
| 2026-12-22 | M15 (6.26): forecasts that track twin worlds (neighbours, relief, soil over 5 years, the whole war rate), `civsim play --forecast` (D101, D102; two agents in parallel); 3,668 checks, 319 viewer checks; hashes unchanged |
| 2026-12-22 | Unity viewer, eleventh pass (6.26): conditions, omens, standing orders' follow-ups, fate state, a data-pack picker; 319 viewer checks |
| 2026-12-22 | M16 (6.27): snapshots in saves (fast load and rewind, checked under Mono), data packs that add techniques, traits and commodities, a speed pass (1.4-1.9× faster, 8-16× less allocation, byte-identical results), `civsim bench` (D103-D106; three agents in parallel); Q13 further answered; 3,806 checks, 177 NUnit; hashes and analyze unchanged |
| 2026-12-22 | M17 (6.28): scenarios redesigned: No dark age, Peace and Feed watch one region; A dynasty waits up to 40 years for a throne; thresholds retuned with the playtester (D107-D109); hashes and analyze unchanged |
| 2026-12-22 | M18 (6.29): ideas die below a floor and customs crowd out (1,000 years 2-3x faster, new hashes), the No dark age and Peace planners rebuilt from probes, the viewer rings scenario regions, backfills history after a fast load, and gets a player packs folder (D110-D112; two agents in parallel); 3,975 checks, 181 NUnit |
| 2026-12-22 | M19 (6.30): the game is named Kleio; a Mac app with a self-test, a start screen with scenario cards, a pause menu, a win/lose banner, autosave and a "How to play" guide generated from Core's tables (D113-D115; three agents in parallel); 414 viewer checks, Core unchanged |
| 2026-12-22 | Saving no longer stalls play (6.31, D116): compiled snapshot writers, autosaves written on a worker; the ruler's-fall forecast fixed for towns in no realm; 3,982 checks, 417 viewer checks |
| 2026-12-23 | Save slots (6.32, D117): several manual saves, an autosave for each of the last 5 games, replace and delete; the instant-loss banner; 3,987 checks, 184 NUnit, 436 viewer checks |
| 2026-12-23 | People tab filters: town, role, name (6.33); readable dropdowns; 452 viewer checks |
| 2026-12-23 | The night sky look (6.34, D118): full-window map, book, inspector, search, timeline, quick levers; 470 viewer checks |
| 2026-12-24 | Sound and motion (6.35, D119): synthesised music and cues, event rings, trade lights, gliding camera and panels, a settings page; 480 viewer checks |
| 2026-12-24 | Skins (6.36, D120): a picker in Settings, Night Sky moved onto the new base, then Atlas (the default) finished: its map, page, ruler, type and sounds |
| 2026-12-24 | Greek Vase finished (6.36): its map, ring, layout, fonts and sounds |
| 2026-12-24 | The freeze (6.37, D121): paced frames; loads, rewinds and saves on a worker; faults contained; a stall log; `tools/soak.sh`; 494 viewer checks |
| 2026-12-24 | Hunting a freeze in Core (6.38): `civsim fuzz` and `bench start`, eight robustness fixes, save version 3; 4,036 checks; hashes unchanged |
| 2026-12-24 | Old worlds without the stalls (6.39): faster timeline and snapshots, rewind snapshots thinned with age, `civsim bench old`; 4,048 checks; hashes and save format unchanged |
| 2026-12-24 | Skins, freeze fixes and core fixes merged: 4,048 core checks, 202 NUnit, viewer checks 584 (Atlas), 582 (Night Sky), 586 (Greek Vase), and the soak passes |
| 2026-12-24 | A gameplay tester (6.40): remote play, `tools/play.py`, the agent, the QA ledger, `tools/check.sh` |
| 2026-12-22 | Unity viewer, twelfth pass (6.27): fast Load and "Load with history", snapshots while playing for rewinds, added commodities' colours and deposit levers; 322 viewer checks |
| 2026-12-24 | The realism release (6.41), rules version 4: ages in office, families, realms that fall, leading priests and local figures, old beginnings, reasons, temples that last; the full gate passes: 5,051 core checks, 239 NUnit, viewer checks 598 (Atlas), 594 (Night Sky), 598 (Greek Vase), and the soak |
