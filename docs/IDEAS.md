# Ideas: fun and replayability

Started 2026-12-26. Nothing here is decided or scheduled. **Idea** is what the owner asked for; **Notes** and **Suggestion** are Claude's, to be changed or thrown out. What gets built moves to `DESIGN.md`.

Status: *idea* (wanted, open questions left), *shaping* (being designed), *ready* (could be built), *built*.

## The owner's ideas

### 1. A card collection (*idea, work in progress*)

**Idea.** Playing cards the player collects over time: characters, leagues, religions and other parts of the game. Striking, fun art on the front; a backstory on the back.

**Notes.**
- The game already writes what the back needs: every person, realm, faith and war has a name, a life and a chronicle.
- Cards need a store of their own, outside any one save: a *player profile* (see "What several ideas share").

**Suggestion.** Cards come from what really happened in the player's worlds, so no two collections are alike. "Cydan of Ulack, who united 22 towns and lost them all in a year" is a card only one player has.
- *Found cards*: made from a world's own people, realms, faiths, wars and wonders. The back tells the true story, with the world's seed and year.
- *Set cards*: a fixed list to complete, the same for everyone (each technique, kind of leader, disaster, goal). Found cards surprise; set cards give something to aim for.
- *Rarity from the event*: common for a long reign, rare for a dynasty of ten rulers or a faith that came back from one town.
- *Art*: put together from drawn parts (portrait, emblem, border, background) in the style of the skin worn, so any number of cards can be made.
- No paid packs and no buying cards.

**Owner, 2026-12-26.** First thought of as something to collect; open to cards doing something in a game. Still to be decided.

**To decide.** If cards do something in a game, what? Found, set, or both? At the end of a game, does the player choose one card of three, or get all they earned?

### 2. More kinds of game (*idea*)

**Idea.** More game types, for example along the lines of capture the flag.

**Notes.** There are seven goals and free play. All are one player helping one thing. What is missing is a rival, a race and a hunt.

**Suggestion.**

| Game | How it is won | New work |
|---|---|---|
| **The relic** (capture the flag) | A sacred relic lies in a town and is carried off when the town falls. Your realm must hold it for 25 years in all | The relic, how it moves, rivals who want it |
| **Rival muses** | Another unseen hand, played by the computer, helps a rival realm. First to the goal wins | A computer player; the test bots are a start |
| **The long war** | Two great alliances; yours must be standing at the end | Alliances |
| **Last town standing** | Disasters grow every ten years; keep one town alive as long as you can. No win, only a record | Rising disasters |
| **The assassin's thread** | A named person must reach old age while others want them dead | Plots against a person |
| **First to the stars** | Reach a late technique before the world falls into a dark age | Idea 6 |

**To decide.** Which first? The relic is closest to the request; Last town standing is probably the least work.

### 3. Difficulties for each game type (*idea*)

**Idea.** Every game type can be played at several difficulties.

**Notes.** Today a card's label (Gentle, Fair, Hard) only tells how often the world does it with no player; it can't be chosen. Most of those numbers are from before the realism release and need measuring again (LEDGER Q17).

**Suggestion.** Four levels, changing four things: the goal (30% of towns, or 40%), how fast influence comes in, which acts are open (idea 4), and how unkind the world is. Each level should be measured with the test bots, so that "Hard" means the same in every game. The simulation itself should keep its rules, so that worlds stay believable.

**To decide.** Names (Mortal, Hero, Titan, Olympian?). Is a harder level open from the start, or won by finishing the one below?

### 4. Acts unlocked as a game goes on (*idea, work in progress*)

**Idea.** In some games and difficulties, "Your hand" starts small and grows. The powerful acts (a ruler's death, good years and the like) must be earned, perhaps with points or in the manner of an RPG.

**Notes.** All 23 acts are open from the start, held back only by influence (30 to begin, 9 a year, 100 at most). Repeated good years may already make The great city too easy (LEDGER Q3), which this could solve.

**Suggestion.** The player earns *renown* in a game by milestones: a good forecast, a famine averted, a goal's quarter reached. Renown buys the next act in one of five paths:

| Path | First | Later | Last |
|---|---|---|---|
| Sky | A dry year | Flood, hard winter | Good years |
| Earth | Open a pass | Enrich soil | Reveal a deposit |
| Body | Ease a plague | | Plague |
| Mind | Whisper | Vision, Inspire, Raise | A ruler's death, mutiny |
| Fate | Omen | Prophecy, standing order | A curse on a house |

There would not be enough renown for everything in one game, so each game is played differently. Paths start again with each new game; what lasts between games is choice, not strength (see the principles).

**To decide.** Renown apart from influence, or one kind of point? In which games? Free play should probably keep everything open.

### 5. More skins, perhaps unlocked by playing (*idea*)

**Idea.** More looks, some earned by playing.

**Notes.** Atlas, Night Sky and Greek Vase exist, and skins are built to be added (DESIGN D120). Each needs its map, timeline, panels, palette, sounds and music.

**Suggestion.** *Illuminated manuscript*, *Woodblock print*, *Clay tablet*, *Mosaic*, *Stained glass*, and a *Satellite* look for the modern age. Tie each to something fitting: Mosaic for a realm that lasts 300 years, Satellite for reaching the modern age. The three there are now stay open to all.

### 6. Techniques up to the modern age and AI (*idea, large*)

**Idea.** More advanced techniques, all the way to AI.

**Notes.** There are 14, from irrigation to iron working and mathematics, in three tiers. This is the largest item here. The world was designed for a single era, so later techniques need the things they act on: cities of millions, factories, schools, states, new kinds of war. Old worlds already strain speed and saves (LEDGER K3, K5).

**Suggestion.** One age at a time, each worth playing by itself:

| Age | Techniques, for example | What it changes |
|---|---|---|
| Classical | Roads, aqueducts, coinage, philosophy, law codes | Bigger realms, faster trade |
| Medieval | Windmills, guilds, compass, universities, gunpowder | Trade by sea, walls stop mattering |
| Early modern | Printing, banking, astronomy, vaccination | Ideas spread fast, fewer plagues |
| Industrial | Steam, railways, electricity, telegraph | Towns swell, news travels at once |
| Modern | Antibiotics, flight, nuclear power, computers | Long lives, terrible wars |
| Information | Internet, gene editing, AI | An ending of its own |

AI could be a last question put to the world, not only a bonus: does it end famine, serve one ruler, or start acting on the world as the player does? A rival hand, born inside the world, would be a fine finale.

**To decide.** How long should a game from first farms to AI take to play? Do the years pass at the same pace throughout?

### 7. The player's history (*basic version built*, DESIGN 6.43)

**Idea.** A record of games played, with wins and losses.

**Suggestion.** A page on the start screen: each finished game with its goal, difficulty, result, score, realm, year and seed; wins and losses by goal; best scores and streaks. "Play this world again" starts the same seed over. The smallest item here, and it brings the player profile that cards, skins and difficulties all need, so it is a good first step.

**Built, 2026-12-26.** The record and its page, with wins, losses and best score in all and by goal, and "Play again" (the same goal and seed). Not yet: streaks, games left unfinished, the end-of-game page.

**To decide.** Does an abandoned game count as a loss? (Suggested: no, it is listed as "left".) Can the record be cleared?

## Ideas from Claude

### Borrowed from other games

- **8a. Offers and dilemmas** (RimWorld's quests). Every few years someone prays to the player: "Spare my son and I will build you a temple." Accept, refuse or ignore, with a real cost, a reward and consequences later. *Probably the most fun for the work: now the player mostly chooses when to act, and the world seldom asks.*
- **8b. Storytellers with characters** (RimWorld). Calm, Drama and Chaos exist as settings. Give each a name, a face, a voice and habits the player comes to know.
- **8c. Art that remembers** (RimWorld, Dwarf Fortress). Towns make statues, songs and epics of what really happened there. They can be read, looted or lost, and are a natural source of cards.
- **8d. World laws** (WorldBox). Switches for a new world: no plagues, long winters, many faiths, short lives. Cheap variety, and good for free play.
- **8e. Follow one house** (Crusader Kings). Choose a family and see the world from its side: its tree, feuds, heirs and shame. It builds on the children and heirs of the realism release.
- **8f. A ladder of difficulty** (Slay the Spire). After a win, the next level adds one twist, not only bigger numbers. A natural form for idea 3.

### Kleio's own

- **8g. The history book.** At the end of a game, Kleio writes the world's history in a few illustrated pages: the great people, the turning points, what the player's hand did. To keep or share as a picture or PDF. *It fits the muse of history, and the parts exist already.*
- **8h. What if?** Go back to a turning point, change one act, and see the two histories side by side. Few games can do this; here the same seed always gives the same world, and rewinding works.
- **8i. World of the day.** One seed and goal a day, the same for everyone, with a code to compare results. Needs no server.
- **8j. Wonders.** Towns raise great works over decades: a library that keeps knowledge, a lighthouse, a colossus. Each can be finished, ruined or fought over.
- **8k. Kinds of ruler.** Kings, councils, tyrants, presidents, each ruling differently. Already a long-term wish of the owner's (LEDGER Q11), and needed for the later ages.
- **8l. Achievements with a wink.** "Not my fault": win without acting. "Oops": end a dynasty by accident. Each gives a set card.

## Principles to hold to (suggested)

1. **Unlocks bring variety, not strength.** Between games, the player earns new looks, cards, goals and twists, not better odds. Slay the Spire chose this so that a win stays the player's own.
2. **The world stays honest.** Goals and difficulties change what the player can do and must reach, not how people in the world behave.
3. **Old saves keep working.** New rules get a new rules version, as One land did.
4. **Everything can be earned by playing**, with no money and no daily chores.

## What several ideas share

- **A player profile** kept apart from saves: history (7), cards (1), skins (5), difficulties won (3), achievements (8l). Build it once, first.
- **An end-of-game page** in place of today's banner: result, story, cards earned, what is new, play again. Used by 1, 3, 5, 7 and 8g.
- **A rules version** for 2, 4, 6, 8a, 8d, 8j and 8k, since they change what happens in a world.

## Suggested order

Not started: the owner has not yet picked a first item (2026-12-26).

1. **The player's history and an end-of-game page** (7). Small, and the ground for the rest.
2. **Difficulties** (3), with every goal's odds measured again.
3. **Offers and dilemmas** (8a), so the world asks something of the player.
4. **Cards, first version** (1): found cards from the end-of-game page, in one art style.
5. **Acts to unlock** (4), in one game type to begin with.
6. **A new game type** (2): The relic, or Last town standing.
7. **Skins to earn** (5) and the **history book** (8g).
8. **The ages** (6), one at a time, after speed and saves in old worlds are sorted out.
