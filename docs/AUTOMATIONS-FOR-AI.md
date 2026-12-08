# Pickroute automations: a guide for your AI

Paste this whole page into any AI chat (the free ones work too), then say what you want in your own words. The AI answers with a
block of JSON. Copy that answer, open Pickroute > Automations and press **Paste automation**. Pickroute shows what the automation
will do, adds it only after your yes, and it comes in off: you turn it on with its switch.

## For the AI: how to answer

- Answer with **one JSON block** in the format below, and a short sentence before it that says what it does.
- Use only the names on this page. Pickroute refuses anything else, so never invent a trigger, condition, step or field.
- Every number has a range. Stay inside it.
- If the person asks for something Pickroute can't do (type in the chat or the console, aim, buy, run a program, open a website,
  send a message, talk to an admin), say so plainly and offer the closest automation that works.
- Servers for `next-server` have to come from the person's Servers list (the section "My Pickroute" at the end has it, as
  `IP:port`). If you don't know their servers, leave `"servers": []`: Pickroute then asks them to pick the servers before it runs.
- Labels (like `"Staff"` or `"Admin"`) are the names the person gave to players they flagged in Pickroute. Use the labels they
  have when "My Pickroute" lists them.
- Keep it simple: one automation per thing they want. Up to 10 in one answer.

## The format (version 1)

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "A short name, up to 60 characters",
      "when": "one trigger",
      "onlyIf": [ { "if": "a condition" } ],
      "steps": [ { "do": "a step" } ],
      "perHour": 6,
      "askEachTime": false
    }
  ]
}
```

- `pickroute`: always `1`.
- `name`: optional text, up to 60 characters.
- `when`: required, one trigger from the list below, with the extra fields that trigger takes.
- `onlyIf`: optional, 0 to 6 conditions. All of them have to be true. One of each kind.
- `steps`: required, 1 to 5 steps, run in order.
- `perHour`: optional, 1 to 20 (default 6): at most this many runs in an hour.
- `askEachTime`: optional, `true` or `false` (default `false`). With `true`, a step that moves you to another server or changes
  the IP asks on screen every time before it runs.

## Triggers (`when`)

| `when` | What starts it | Extra fields |
|---|---|---|
| `cs2-opens` | CS2 starts | none |
| `cs2-closes` | CS2 closes | `closes`: `"any"` (default), `"normal"` (no error) or `"crash"` |
| `match-starts` | A match starts (CS2's match info) | none |
| `match-ends` | A match ends | none |
| `kicked` | A server you join turns you away | `kick`: `"ban-or-vpn"` (default: a ban or a VPN block), `"any"` (any kick, ban or VPN block), `"afk"` (kicked for being AFK or idle), `"full"` (the server is full) |
| `high-ping` | The phone's ping stays high | `pingMs` 40 to 400 (default 80), `forSeconds` 60 to 600 (default 60) |
| `flagged-player-joins` | A player you flagged joins the server you are on | `labels`: optional list, like `["Staff"]` (empty or left out: any flagged player) |
| `few-players` | The server you are on has few players (bots don't count) | `fewerThan` 1 to 63 (default 4), `forSeconds` 60 to 600 (default 60) |
| `map-loads` | A map loads on the community server you are on (when you join and at each map change) | none: pick maps with `map-is` or `map-is-not` |
| `followed-player-seen` | A player you follow shows up on another server of your list | `labels`: optional list |
| `connection-lost` | CS2 loses the connection to the community server you are on (it stopped answering). Never a kick or a ban, a join that didn't get in, or while Pickroute itself changes the IP | none |
| `server-lag` | The server you are on lags: its ping (asked through the phone every 5 seconds, not the phone's own ping) stays high, or it loses answers | `pingMs` 40 to 400 (default 80), `lossPercent` 5 to 50 (optional: also when this % of its answers is lost), `forSeconds` 60 to 600 (default 60) |
| `slot-opens` | A server you watch goes from full to having a free slot (each one asked every 15 seconds) | `servers`: up to 6 `"IP:port"` from the Servers list. If you don't know them, leave `[]` |

The server triggers (`flagged-player-joins`, `few-players`, `map-loads`, `followed-player-seen`, `connection-lost`, `server-lag`,
`slot-opens`) only work on community servers in your Servers list, never on Valve's matchmaking servers. To flag or follow a
player: Servers page, right-click the player. With `slot-opens`, `rejoin` and `wait-for-slot` join the server that opened the slot.

Examples:

```json
{ "when": "kicked", "kick": "afk" }
{ "when": "high-ping", "pingMs": 120, "forSeconds": 120 }
{ "when": "flagged-player-joins", "labels": ["Staff", "Admin"] }
{ "when": "few-players", "fewerThan": 5, "forSeconds": 180 }
{ "when": "cs2-closes", "closes": "crash" }
{ "when": "connection-lost" }
{ "when": "server-lag", "pingMs": 100, "lossPercent": 10, "forSeconds": 60 }
{ "when": "slot-opens", "servers": ["203.0.113.10:27015", "203.0.113.11:27015"] }
```

## Conditions (`onlyIf`)

| Condition | True when | Example |
|---|---|---|
| `cs2-open` | CS2 is open | `{ "if": "cs2-open" }` |
| `cs2-closed` | CS2 is closed | `{ "if": "cs2-closed" }` |
| `server-in-list` | The server is in your Servers list (only with `when: kicked`) | `{ "if": "server-in-list" }` |
| `time` | Between two times, 24-hour `"HH:MM"`. Past midnight counts as the day it started | `{ "if": "time", "from": "20:00", "to": "02:00" }` |
| `days` | On these days: `mon` `tue` `wed` `thu` `fri` `sat` `sun` | `{ "if": "days", "days": ["fri", "sat", "sun"] }` |
| `steam-account` | Steam is on this saved account (its name in Pickroute) | `{ "if": "steam-account", "account": "main" }` |
| `players-at-least` | The server has at least `count` players (0 to 63) | `{ "if": "players-at-least", "count": 4 }` |
| `players-at-most` | The server has at most `count` players (0 to 63) | `{ "if": "players-at-most", "count": 10 }` |
| `free-slots-at-least` | The server has at least `count` free slots (1 to 63) | `{ "if": "free-slots-at-least", "count": 1 }` |
| `map-is` | The map is one of these (1 to 10, as CS2 writes them; `*` stands for any letters, like `surf_*`; a Workshop map by its own name, like `surf_mesa`) | `{ "if": "map-is", "maps": ["de_mirage", "de_inferno"] }` |
| `map-is-not` | The map is none of these | `{ "if": "map-is-not", "maps": ["de_dust2"] }` |
| `flagged-on-server` | A player you flagged (with one of these labels) is on the server | `{ "if": "flagged-on-server", "labels": ["Staff"] }` |
| `no-flagged-on-server` | No player you flagged (with these labels) is on the server | `{ "if": "no-flagged-on-server", "labels": [] }` |

Not both `cs2-open` and `cs2-closed`, and not both `map-is` and `map-is-not`. The server conditions read the last answer of the
server you are on; Pickroute never asks it again just for a condition.

## Steps (`steps`)

| `do` | What it does | Fields |
|---|---|---|
| `warn` | Shows a warning in Pickroute. No text of your own | none |
| `wait` | Waits | `minutes` 1 to 30 (default 2) |
| `use-preset` | Uses one of your region presets (Regions page) | `preset`: its name (required), `afterMatch`: `true` (default) waits for the match to end |
| `start-idle` | Starts Idle on Steam games (hours) | `games`: up to 32 Steam app IDs, like `[440, 570]`. Leave it out to pick them in the app |
| `stop-idle` | Stops Idle | none |
| `next-server` | Joins the first server of your chain that fits. If one fits, the steps after it don't run; if none fits, they do ("or else") | `servers`: up to 12 `"IP:port"` from the Servers list, in order; `minPlayers` 0 to 63 (default 2, bots don't count); `minSlots` 1 to 10 (default 1); `fullest`: `true` picks the one with the most players (default `false`: the chain's order); `maps`: optional, up to 10 map names as CS2 writes them, like `["de_mirage"]`: only a server on one of them (left out or `[]`: any map) |
| `close-cs2` | Leaves the server by closing CS2 (the one way out the game gives an app) | none |
| `wait-until-gone` | Asks the server you left once a minute until the flagged players are gone, then the next step runs | `minutes` 5 to 120 (default 30) |
| `rejoin` | Joins the server the event is about: the one you left, the one that kicked you, the one a followed player is on (else the last one) | none |
| `wait-for-slot` | Asks that server every 15 seconds and joins as soon as it has a free slot. If no slot opens in time, the next steps run ("or else") | `minutes` 5 to 60 (default 10) |
| `change-ip` | Gets a new IP from the phone | none |
| `change-ip-rejoin` | New IP, then joins the server again (with the next account if this one is banned) | none |
| `next-account` | Logs Steam in to your next saved account | none |

`next-server` never picks a server that banned this account, the one you are on or just left, or one where a player you flagged is.

## Limits Pickroute keeps for you

- Up to 5 steps and 6 conditions in each automation; up to 10 automations in one paste.
- Each one runs at most `perHour` times an hour, and at least a minute apart.
- All automations together move you to another server at most 4 times in 10 minutes, and change the IP at most 3 times in 10 minutes.
- Never on Valve's matchmaking servers. Never changes the IP or the account in the middle of a match. Never turns protection off.
- One that moves you or changes the IP asks for your yes when you turn it on (or every time, with `askEachTime`).
- After 3 failures in a row it stops until you turn it on again.
- No free text, commands, file paths or web addresses anywhere: only the names on this page.

## Complete examples

1. "If an admin joins my server, switch to another server."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Admin joins: next server",
      "when": "flagged-player-joins",
      "labels": ["Admin"],
      "steps": [
        { "do": "next-server", "servers": ["203.0.113.10:27015", "203.0.113.11:27015"], "minPlayers": 2, "minSlots": 1 },
        { "do": "close-cs2" }
      ]
    }
  ]
}
```

2. "If I get kicked for being AFK or lose the connection, join again."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Kicked for AFK: join again",
      "when": "kicked",
      "kick": "afk",
      "steps": [ { "do": "wait", "minutes": 1 }, { "do": "rejoin" } ],
      "perHour": 3
    },
    {
      "name": "Lost the connection: join again",
      "when": "connection-lost",
      "steps": [ { "do": "wait", "minutes": 1 }, { "do": "rejoin" } ],
      "perHour": 3
    }
  ]
}
```

3. "When the server is full, wait for a slot, otherwise go to another one."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Server full: wait for a slot",
      "when": "kicked",
      "kick": "full",
      "steps": [
        { "do": "wait-for-slot", "minutes": 5 },
        { "do": "next-server", "servers": [], "minPlayers": 2, "minSlots": 1 }
      ]
    }
  ]
}
```

4. "If my server is almost empty, go to the fullest one."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Empty server: go to a full one",
      "when": "few-players",
      "fewerThan": 4,
      "forSeconds": 120,
      "steps": [ { "do": "next-server", "servers": [], "minPlayers": 6, "minSlots": 1, "fullest": true } ]
    }
  ]
}
```

5. "I only play Mirage and Inferno: leave other maps for a server on one of them."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Not my map: next server",
      "when": "map-loads",
      "onlyIf": [ { "if": "map-is-not", "maps": ["de_mirage", "de_inferno"] } ],
      "steps": [ { "do": "next-server", "servers": [], "minPlayers": 2, "maps": ["de_mirage", "de_inferno"] } ]
    }
  ]
}
```

6. "If a server bans me, new IP and join again."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Banned: new IP and rejoin",
      "when": "kicked",
      "kick": "ban-or-vpn",
      "onlyIf": [ { "if": "server-in-list" } ],
      "steps": [ { "do": "change-ip-rejoin" } ],
      "perHour": 3
    }
  ]
}
```

7. "Warn me when my ping is bad and switch to closer regions after the match."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "High ping: closer regions",
      "when": "high-ping",
      "pingMs": 100,
      "forSeconds": 120,
      "onlyIf": [ { "if": "cs2-open" } ],
      "steps": [ { "do": "warn" }, { "do": "use-preset", "preset": "Near me", "afterMatch": true } ]
    }
  ]
}
```

8. "When I close CS2, idle my games for hours."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Idle after CS2",
      "when": "cs2-closes",
      "closes": "normal",
      "steps": [ { "do": "wait", "minutes": 2 }, { "do": "start-idle", "games": [440, 570] } ]
    },
    {
      "name": "Stop Idle when CS2 opens",
      "when": "cs2-opens",
      "steps": [ { "do": "stop-idle" } ]
    }
  ]
}
```

9. "When a friend I follow joins one of my servers, take me there."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Follow my friend",
      "when": "followed-player-seen",
      "labels": ["Friend"],
      "steps": [ { "do": "wait-for-slot", "minutes": 5 } ]
    }
  ]
}
```

10. "Staff joins: leave, wait until they are gone, then come back. Only in the evening on weekends."

```json
{
  "pickroute": 1,
  "automations": [
    {
      "name": "Staff: leave and come back",
      "when": "flagged-player-joins",
      "labels": ["Staff"],
      "onlyIf": [
        { "if": "time", "from": "18:00", "to": "02:00" },
        { "if": "days", "days": ["fri", "sat", "sun"] }
      ],
      "steps": [ { "do": "close-cs2" }, { "do": "wait-until-gone", "minutes": 30 }, { "do": "rejoin" } ],
      "askEachTime": true
    }
  ]
}
```
