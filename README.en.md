# Cataclysm

[简体中文](README.md)

Cataclysm adds violent tornadoes and volcanic disasters to Vintage Story. Tornadoes follow a curved track beneath a thunderstorm, lifting loose items and leaving damage in forests and fields. In standard worlds, volcanoes form with craters and layered rock. From a ridge across the wind, you can watch the ash column rise and lightning branch inside it. Lava cools into rock on the slopes, volcanic bombs leave impact craters, and vanilla fire can spread through grass and trees.

| Mod ID | Mod version | Supported game versions | Install on |
| --- | --- | --- | --- |
| `cataclysm` | 1.0.0 | 1.23.x only, tested on 1.23.0-pre.2 | The client for single player, or the server and every client for multiplayer |

## Installation and handbook

Place `cataclysm_1.0.0.zip` in the `Mods/` folder of your game data directory. To update, stop the game or server, replace the old ZIP and restart.

Open the survival handbook and search for **Cataclysm**. Its four linked guides cover field geology, eruption stages, secondary events and commands. The guides are available in English and Chinese and follow the game’s language setting.

## Violent tornado

Enter **`/cataclysm trigger 11`** in overworld chat for immediate touchdown at your position. Use `/cataclysm start 11` to watch the rotating cloud base during the warning phase. Both commands require `controlserver`.

Tornadoes can form near players in warm, wet conditions with enough wind. By default the eye follows a curved track about 287 blocks downwind inside a 360-block event radius. The updraft expands and contracts around a nominal radius of 72 blocks. Clouds roll and darken, and occasional lightning lights up the curved funnel. Dust feeds inward at ground level and spins faster near the core. Wood fragments and stones spiral upward through slanting rain, and gusts throw some of them clear. The wind also lifts exposed animals and survival players.

![A tornado funnel stretches from low clouds to a wooded ridge, lifting dust from the ground](docs/images/violent-tornado.webp)

| Along the track | What to look for |
| --- | --- |
| Naturally grown trees | Trunks fall downwind and snap into debris when the landing is blocked. Branches and leaves are torn from the same crown over successive gusts. |
| Flowers, grass and turf | Exposed flowers are uprooted. Flattened tall grass can regrow through the native grass cycle. Near the eye, torn turf exposes bare soil. |
| Crops and farmland | The wind uproots crops. Damaged farmland, including fallow plots, returns to bare soil of the same fertility and needs tilling again. |
| Buildings and loose items | Some exterior walls and roof sections can tear away. Loose stones, sticks and building drops can become airborne. An intact roof shelters crops and loose items underneath. |

To inspect a storm track, pick a loaded field or woodland edge, stand about 180–250 blocks to one side and enter `/cataclysm trigger 11 X Y Z` with the site's map coordinates. If the command returns `#17`, use `/cataclysm status 17` to check the eye's location, direction and damaged block count. Look for concentrated damage along the eye's path and scattered damage farther out. Use `/cataclysm stop 17` to end the event. Fallen timber and damaged fields persist in the save.

Terrain damage is processed during the active phase in loaded chunks. With the default settings, the eye can affect terrain along its track while a player is within about 268 blocks of it. Claim protection is on by default and covers the original tree, its landing site and farmland. The warning, active and recovery phases last 0.04, 0.16 and 0.035 in-game days by default.

## Trigger an eruption

Enter **`/cataclysm erupt major`** in overworld chat to start a major eruption at ground level at your location. Commands require the `controlserver` privilege. Lava, impacts, fire and subsidence can change the saved world.

1. **Find a natural vent.** Enter `/cataclysm locate volcano 4096` and record the map coordinates on the “Confirmed generated volcano” line. If you only get a seed candidate, visit the area to load its chunks, then repeat the query to see whether a volcano formed there. Locations depend on the world seed and local terrain.
2. **Watch from a ridge.** Choose a ridge about 150–250 blocks from the vent with a clear view of the summit. Keep the vent chunks loaded and enter `/cataclysm erupt major X Y Z`, substituting the vent’s map coordinates. X and Z are relative to the default spawn, and the ground surface determines the vent’s elevation. Both `normal` and `major` start at stage 3. To watch the full sequence from geological unrest, use `/cataclysm start 34 X Y Z`.
3. **Visit each stage.** If chat returns `#17`, enter `/cataclysm stage 17 1` to return to unrest. Change the last number to 2, 3, 4 or 5. The **event type** for eruptions is `34`. The **instance ID** in this example is `17`. Use `/cataclysm status 17` for the current stage, pressure and downwind direction.
4. **End the test.** Run `/cataclysm stop 17` with the main eruption’s instance ID to end the eruption and its secondary events. Terrain changes, impact craters and charred wood persist. Existing lava sources cool as the area continues to update.

## Five stages at the same volcano

All five screenshots show the same volcano in a single-player world. The seed is `1287296565`, and the vent is at map coordinates `-272 153 627`. The eruption was advanced with the stage command and photographed from the crater and a nearby ridge.

### 1 · Geological unrest

At the rim, occasional wisps of steam rise from bare rock. The first fissures open and nearby observers can hear intermittent rumbling. The outline of the cone is still clear from a distance.

![Small wisps rising from the bare crater during geological unrest](docs/images/01-unrest.png)

### 2 · Intensifying vent activity

Steam and pale ash form a continuous plume. Its narrow base marks the vent, while the top begins to bend downwind.

![A pale column bending downwind above the summit during venting](docs/images/02-venting.png)

### 3 · Explosive eruption

A dark column rises and spreads overhead. At its base, fountains of lava, bombs and expanding dust rings accompany the bursts. Powerful eruptions can also produce the lightning shown below.

![Side view of the dark eruption column during the explosive stage](docs/images/03-blast.png)

### 4 · Sustained eruption

From above the rim, embers are visible through smoke close to the rocks. Individual bursts grow less frequent. Lava can spill through a low point in the rim while ground currents and ashfall develop elsewhere.

![Looking down on the rim, smoke and glowing ejecta during sustained activity](docs/images/04-sustained.png)

### 5 · Waning and recovery

The vent stops throwing out rock and the remaining plume thins. Lava from earlier activity takes time to cool, and the ash cloud continues to disperse downwind.

![Residual smoke over the summit during recovery](docs/images/05-waning.png)

## At the vent, inside the cloud and on the slope

**Crater close-up.** From the rim, bright spatter and incandescent particles stand out against the darker ash behind them.

![Hot ejecta rising above the crater during the main blast](docs/images/vent-spatter.png)

**Volcanic lightning.** Branching lightning briefly illuminates the ash surrounding it. Thunder arrives later for observers farther from the eruption.

![A branching flash lighting the upper part of the ash column](docs/images/volcanic-lightning.png)

**Downwind ashfall.** Follow the direction reported by `/cataclysm status ID` into the ash band and the distant hills fade into haze. Step under a roof to see it intercept the falling ash. By default, a major eruption has a 448-block event radius, and its ash can extend up to 2,048 blocks downwind. Visibility depends on the stage and your position relative to the plume.

![Looking toward the vent from inside the downwind ash cloud](docs/images/downwind-ash.png)

**Pyroclastic current.** The dark current hugs the ground as it spreads into connected low terrain. Trigger event 37 and watch from the side to see its position against the rock face.

![A ground-hugging pyroclastic cloud near the crater](docs/images/pyroclastic-current.png)

**Vegetation fire.** Use `/cataclysm trigger 35` on a grassy slope to watch the lava front ignite nearby vegetation. In this photograph, vanilla tall grass is burning at the water’s edge. The inner crater is mostly bare rock. On the outer slopes, grass and trees provide fuel for a longer burn.

![Vanilla tall grass ignited beside a lava front on a waterside slope](docs/images/grass-fire.png)

## A cross-section through the volcano

**The whole cone.** For this screenshot, foreground terrain chunks were hidden on the client and the game remeshed the newly exposed block faces. The cut passes about 13 blocks from the vent. Dark lava beds and paler bands overlie a thick granite basement. The flanks meet the surrounding grassland and shore.

![In-game cross-section showing the cone, its layers and the land on either side](docs/images/geology-section.png)

**The beds up close.** The exposed face contains basalt, andesite, tuff and scoria. The white streak in the dark basalt is quartz. Thicker lava beds can contain lava tubes. Vanilla caves and ore deposits also form in the cone, and the host rock and world seed determine which ores occur. Use `/cataclysm terrain X Y Z` to read the block codes and elevations in the top 32 blocks of that column.

![Close view of volcanic beds and the white quartz streak in basalt](docs/images/geology-beds.png)

## Event catalogue

Use `/cataclysm info TYPE` for field notes. The numeric ID and the code both work as the event type.

| ID | Code | What to observe |
| --- | --- | --- |
| 10 | `volcanic-earthquake` | Rumbling, tremors and rockfalls on steep slopes |
| 11 | `violent-tornado` | A moving funnel lifts items, fells trees, flattens grass and damages fields and buildings |
| 34 | `volcanic-eruption` | Five-stage eruption with secondary events tied to pressure, progress and terrain |
| 35 | `lava-flow` | Crater pooling, overflow, steam on water contact, ignition and cooling to basalt |
| 36 | `ashfall` | Dimmer skies, haze and falling ash outdoors downwind |
| 37 | `pyroclastic-flow` | Ground-hugging hot clouds, stripped vegetation and charred wood |
| 38 | `volcanic-bombs` | Three sizes of basalt projectile, glowing trails, impact craters and fragments |
| 39 | `volcanic-gas` | Fissure emissions and gas pooling in connected low terrain |
| 40 | `volcanic-winter` | Regional dimming and cooling, reaching a 12 °C drop at the centre |
| 41 | `caldera-collapse` | Gradual subsidence and exposed rock. Rain can form a shallow lake in a closed basin |
| 61 | `lahar` | Ash meeting surface water can start a muddy current that follows channels and deposits muddy gravel |

## Command reference

Prefix each subcommand with `/cataclysm`. Square brackets mark optional arguments.

| Subcommand | Purpose |
| --- | --- |
| `help`, `list`, `info TYPE` | Show commands, list event types or read the field notes for a type |
| `locate volcano [radius] [X Y Z]` | Search from your position or a map location. Default 4,096 blocks, accepted range 1–8,192 |
| `terrain [X Y Z]`, `forecast [X Y Z]` | Survey the terrain, rock and pressure, or check natural onset conditions and nearby activity |
| `start TYPE [X Y Z]`, `trigger TYPE [X Y Z]` | Start an event in its warning or active period, respectively |
| `erupt normal [X Y Z]`, `erupt major [X Y Z]` | Immediately start a normal or major eruption at a loaded surface |
| `status [ID]` | List instances or inspect one instance’s stage, front or wind direction as applicable |
| `stage ID 1–5` | Move a live main eruption to a specific visible stage |
| `advance ID`, `peak ID` | `advance` moves an event through warning, activity, recovery and completion, one period at a time. `peak` jumps to late activity and checks which secondary events can start |
| `stop ID`, `history [count]` | End an instance or inspect recent history. Default 10 entries, accepted range 1–50 |

## Configuration, saves and building

Server settings are stored in `ModConfig/cataclysm.json`.

| Setting | Default | Controls |
| --- | --- | --- |
| `NaturalEvents`, `GenerateVolcanoes` | `true`, `true` | Natural activity and volcano generation in new standard-world chunks |
| `DisabledDisasters` | `[]` | Event codes to disable |
| `DurationMultiplier`, `MajorAshRadius` | `1`, `2048` | Event duration and the ash range limit for major eruptions. The main event’s default warning, active and recovery periods last 0.18, 0.38 and 1 in-game days |
| `RadiusByTier` | `[32,72,160,448,2048]` | Base radius in blocks for the five severity tiers. Tornadoes use five times the tier-two value as their event radius |
| `LocalCooldownDays`, `RegionalCooldownDays`, `MajorCooldownSeasons` | `3`, `7`, `[1,2,4]` | Time before another natural event of that tier can start in the region. Tiers 1 and 2 use game days, and tiers 3–5 use seasons |
| `PlayerActivityRadius`, `BlockWritesPerSecond`, `MaxActiveEvents` | `160`, `96`, `16` | Player simulation radius, block writes per second shared across events and simultaneous active events. Tornadoes add 1.5 times their nominal wind radius to the player distance check |
| `ProtectClaims` | `true` | Restricts terrain edits in claimed land. Subsequent fire and fluid spread use vanilla mechanics |

Client settings in `ModConfig/cataclysm-client.json` control reduced visual effects (`LowEffects`, default `false`), camera shake intensity (`CameraShake`, `0.55`) and sound volume (`Volume`, `0.65`). Event progress is saved with the world. When a player approaches a natural crater in an older save, the mod gradually clears residual turf and tall grass from exposed rock. New volcanic strata form as standard worlds generate new chunks.

To build from source, install the .NET 10 SDK and point `VINTAGE_STORY` at the local Vintage Story 1.23 installation. Run the following command in the project directory.

```powershell
dotnet build Cataclysm.csproj -c Release
```

The installable mod is written to `artifacts/cataclysm_1.0.0.zip`. The dedicated-server acceptance mod lives in [tests/ServerChecks](tests/ServerChecks).

## License and project references

Cataclysm's original code, shaders and documentation are available under the [MIT License](LICENSE).

VS-Terrain-Diffusion, Alterrain and VSRiverGen served as design references for terrain and waterways. During development, MVL's VSRun launched the offline client for eruption tests and in-game screenshots.

Runtime references include the Vintage Story API, the Essentials and Survival modules, and the copies of Harmony, protobuf-net and Newtonsoft.Json supplied with the game. Cataclysm uses Harmony to adjust ash cloud rendering and protobuf-net to synchronize event state. Third-party libraries and game assets, including the artwork visible in the screenshots, retain their respective licenses.
