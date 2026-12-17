# CIVIL EMPIRE — Complete System Architecture

## 1. High-Level Overview
**Civil Empire** is a server-authoritative 3D Android construction simulation game built on:
- **Client**: Unity 6 (`6000.6.12f1`), Universal Render Pipeline (URP 17.6), C#, New Input System, uGUI, Blender 5.3 procedural/PBR 3D assets, Photon Fusion adapter + WebSocket real-time client.
- **Backend**: NestJS (TypeScript), REST API + Socket.IO/WebSocket Gateway, PostgreSQL 19 (persistent relational ledger & spatial state), Redis (session cache, market ticker, BullMQ background jobs for EMIs, rentals, inspections, worker salaries, and weather ticks).
- **Admin Dashboard**: Next.js (App Router, TypeScript, Tailwind CSS) live operations & moderation console backed by NestJS Admin APIs.
- **External Integrations (Pluggable Providers)**:
  - **Multiplayer**: Photon Fusion (`FUSION_WEAVER` adapter) + real-time NestJS WebSocket state sync fallback so local/CI multiplayer works out-of-the-box and Photon Fusion drops in seamlessly with an App ID.
  - **Auth & Notifications**: Firebase Auth ID token verification (`FIREBASE_AUTH`) + FCM push notifications + secure JWT dev/guest auth.
  - **Monetization**: Google AdMob Rewarded Ads (`ADMOB_ENABLED`) with server-side SSV (Server-Side Verification) token validation + deterministic dev verification mode for testing extra worker slots.

---

## 2. Repository Layout
```text
e:\UnityProjects\CivilEmpire\
├── Assets/
│   ├── CivilEmpire/
│   │   ├── AssemblyDefinitions/      # CivilEmpire.*.asmdef modular boundaries
│   │   ├── Audio/
│   │   ├── Materials/                # URP Lit PBR materials
│   │   ├── Models/                   # Blender-exported FBX/GLB assets
│   │   ├── Prefabs/                  # Characters, Vehicles, Buildings, UI, Tools
│   │   ├── Scenes/
│   │   │   ├── Boot.unity            # Services, Auth, Quality init
│   │   │   └── CivilCity.unity       # Playable open-world city & construction sandbox
│   │   ├── ScriptableObjects/        # ZoneCatalog, MaterialCatalog, BankCatalog, StageCatalog
│   │   ├── Scripts/
│   │   │   ├── Core/                 # GameBootstrap, ServiceLocator, SaveSystem, EventBus, GraphicsQuality
│   │   │   ├── Player/               # FPS/TPS/FreeCam rig, Mobile Joystick, Touch Look, Interaction
│   │   │   ├── World/                # CityGrid, Zones (Residential/Commercial/Industrial), Weather & Day/Night
│   │   │   ├── Land/                 # Plot purchasing, Ownership Certificates, Zoning Rules
│   │   │   ├── Banking/              # 6 Fictional Banks, Loans, Interest, EMI Scheduler
│   │   │   ├── Workers/              # NPC & Online Workers, XP/Levels, Professions, 4+Ad Slots
│   │   │   ├── Architecture/         # 2D Grid Floor Plan Editor + Real-time 3D Procedural Preview
│   │   │   ├── Construction/         # 10 Construction Stages, Tool Interactions, Permits & Inspections
│   │   │   ├── Market/               # 11 Materials Marketplace, Suppliers, Dynamic Pricing
│   │   │   ├── Vehicles/             # Excavator, Concrete Mixer, Dump Truck, Tower Crane
│   │   │   ├── Property/             # Valuation, Selling, Rental Yield, Company Expansion
│   │   │   ├── Modes/                # Career, Multiplayer, Free-Build Mode Controllers
│   │   │   ├── Network/              # REST API Client, JWT/Firebase Auth, Reconnection & Autosave
│   │   │   ├── Multiplayer/          # Photon Fusion + WebSocket Sync, Contracts, Bidding, Co-op Build
│   │   │   ├── Ads/                  # Google AdMob Rewarded Slot Bridge + SSV
│   │   │   └── UI/                   # HUD, Role Switcher, Modals (Bank, Market, Workers, Arch, CityMap)
│   │   └── Tests/
│   │       ├── EditMode/             # Pure C# domain & math unit tests
│   │       └── PlayMode/             # Scene integration & gameplay loop tests
├── ArtSources/
│   └── Blender/                      # Blender 5.3 Python asset generation scripts
├── Backend/                          # NestJS + PostgreSQL + Redis + WebSockets + BullMQ
├── AdminDashboard/                   # Next.js Admin Operations Console
└── Docs/                             # Architecture, Roadmap, API & DB Specs
```

---

## 3. Gameplay & Domain Architecture

### 3.1 Roles & Modes
- **Roles**:
  - **Owner / Engineer**: Purchases land, takes bank loans, designs 2D/3D blueprints, applies for government permits & inspections, buys materials & machinery, hires NPC/online workers, posts/accepts contracts, sells/rents finished buildings, expands company tier.
  - **Worker**: Accepts contract jobs or co-op site invites, performs active construction stage tasks (excavation, rebar tying, pouring concrete, masonry, wiring, plumbing, painting), earns XP, levels up professions, receives wages/salaries.
- **Game Modes**:
  - **Career Mode**: Starting capital ($150,000), permits required, bank EMIs active, market fluctuations, progression & company tiers.
  - **Multiplayer Mode**: Shared city session, live contract bidding, player-to-player hiring, cooperative construction progress synced in real time.
  - **Free-Build Mode**: Unlimited materials & capital, instant permit bypass toggle, unrestricted blueprint & 10-stage showcase sandbox.

### 3.2 Open-World City & Zoning
- **3 Districts / Zones**:
  1. **Residential Zone**: Bungalows, Duplexes, Apartment Towers (strict height/noise limits, residential permit).
  2. **Commercial Zone**: Retail Plazas, Office Towers, Hotels (medium-high FAR, parking/fire inspection rules).
  3. **Industrial Zone**: Warehouses, Concrete Plants, Logistics Hubs (heavy vehicle access, environmental clearance).
- **Ownership Certificates**: Cryptographically/server-issued deed ID (`CE-DEED-YYYY-XXXX`), zone compliance metadata, purchase price, encumbrance (mortgaged/freehold).

### 3.3 Six Fictional Banks & EMI Engine
| Bank | Focus | Base APR | Max Tenor | Min Credit Score |
| :--- | :--- | :---: | :---: | :---: |
| **Apex Civic Bank** | Starter & Residential | 6.5% | 36 cycles | 550 |
| **Meridian Trade Trust** | Commercial Developments | 8.2% | 48 cycles | 620 |
| **Ironclad Industrial Finance** | Machinery & Warehouses | 9.5% | 60 cycles | 650 |
| **Vertex MicroCredit** | Fast Short-Term Liquidity | 12.8% | 12 cycles | 450 |
| **Sovereign Infrastructure Guild** | Mega-Projects & Towers | 5.4% | 72 cycles | 760 |
| **Horizon Cooperative Savings** | Worker-to-Owner Transition | 7.1% | 24 cycles | 500 |

- **EMI Formula**:
  $$\text{EMI} = P \cdot \frac{r(1+r)^n}{(1+r)^n - 1}$$
  where $r = \frac{\text{APR}}{12 \times 100}$ and $n$ is remaining installments. Server processes scheduled EMIs atomically in PostgreSQL transactions, tracks missed payments, and updates credit score.

### 3.4 Workers, Professions & Ad-Unlocked Slots
- **Professions**: `ExcavatorOperator`, `SteelFixer`, `Mason`, `Carpenter`, `Plumber`, `Electrician`, `Painter`, `SiteSupervisor`.
- **Slots**: Base **4 free worker slots**; players can watch a **Google AdMob Rewarded Ad** (verified via SSV callback/nonce) to unlock additional slots up to max cap (e.g., 12), persisted on the server.
- **Progression**: Workers earn XP per completed task/stage; leveling increases work speed multiplier and daily/cycle salary.

### 3.5 Architecture Editor & 10-Stage Construction Pipeline
- **2D Floor Plan Editor**: Interactive grid canvas allowing placement of Rooms (Living, Kitchen, Bedroom, Office, Warehouse, Restroom, Stairwell), Structural Columns, Load-Bearing Walls, Doors, Windows, and Floor Count (1–10 stories). Validates structural connectivity, setbacks, and zoning FAR.
- **3D Blueprint Preview**: Dynamically generates a 3D wireframe/hologram + structural preview inside the plot bounds directly from the 2D floor plan data.
- **10 Sequential Construction Stages** (each with material requirements, labor work units, 3D visual meshes, and inspection gates):
  1. `Excavation` (soil pit mesh, earthwork particles)
  2. `Foundation` (footings + concrete slab bed; requires Cement, Sand, Aggregate)
  3. `SteelReinforcement` (vertical & horizontal rebar cages; requires Steel)
  4. `Columns` (vertical RC columns; requires Cement, Sand, Aggregate, Steel)
  5. `Beams` (tie beams & lintels; requires Cement, Sand, Aggregate, Steel, Wood)
  6. `Brickwork` (perimeter & partition masonry with window/door cutouts; requires Bricks, Cement, Sand)
  7. `Slabs` (floor/roof concrete decking; requires Cement, Sand, Aggregate, Steel)
  8. `Plumbing` (supply/drainage pipe risers & fixtures; requires Pipes)
  9. `ElectricalWork` (conduit runs, distribution panels, lighting fixtures; requires Wires)
  10. `Finishing` (plaster, paint, glazing, floor tiles, facade trim; requires Paint, Glass, Tiles, Wood)

- **Government Permits & Inspections**:
  - Pre-construction **Building Permit** checks zone compatibility, setbacks, and height limit.
  - Mid-build **Structural Inspection** (after Stage 7 `Slabs`) and **Final Occupancy Inspection** (after Stage 10 `Finishing`). Inspectors verify structural quality and MEP compliance before issuing Occupancy Certificate (unlocking sale/rental).

### 3.6 Materials Marketplace & Machinery
- **11 Materials**: `Cement`, `Sand`, `Aggregate`, `Steel`, `Bricks`, `Wood`, `Glass`, `Tiles`, `Pipes`, `Wires`, `Paint` with supply/demand price drift cached in Redis.
- **Suppliers**: `Civic Bulk Depot`, `Metro Steelworks`, `Timber & Glass Co.`, `ElectroFlow Supply` (varying bulk discounts & delivery speeds).
- **Machinery & Vehicles**:
  - `Excavator` (boosts Stage 1 Excavation speed + drivable boom/bucket)
  - `ConcreteMixer` (boosts Stages 2, 4, 5, 7 concrete pours + rotating drum)
  - `DumpTruck` (bulk material hauling capacity + tipper bed)
  - `TowerCrane` (high-rise Stages 3–7 heavy lift speed boost)

---

## 4. Security, Anti-Cheat & Server Authority
- All mutations to **Cash Balance, XP, Land Ownership, Bank Loans, EMI Deductions, Worker Slots, Material Inventory, Contract Escrow, and Property Sales** execute **exclusively on the NestJS server** inside PostgreSQL `SERIALIZABLE` / row-locked (`SELECT ... FOR UPDATE`) transactions.
- **Anti-Cheat Engine**:
  - Rate limiting & idempotency keys (`X-Idempotency-Key`) preventing duplicate reward/sale requests.
  - Plausibility checks on construction progress deltas (work rate bounded by hired worker speed + vehicle multipliers + elapsed server time).
  - Signed action audit log (`anti_cheat_events` table) surfaced in the Next.js Admin Dashboard with severity flags and player freeze capability.
- **Autosave & Reconnection**:
  - Periodic delta sync every 15s + immediate sync on critical transactions + offline queue with server reconciliation on WebSocket reconnect.

---

## 5. Android Optimization & Quality Presets
- **4 Runtime Quality Tiers** (`Low`, `Medium`, `High`, `Ultra`):
  - Adjusts URP `renderScale` (`0.65`, `0.8`, `1.0`, `1.1`), shadow distance (`25m`, `45m`, `70m`, `100m`), shadow resolution (`512`, `1024`, `2048`, `2048`), shadow cascades (`1`, `2`, `2`, `4`), MSAA (`Off`, `2x`, `4x`, `4x`), LOD bias, and target FPS (`30`, `30`, `60`, `60`).
- **Mobile Controls**: Virtual left thumbstick, right-half touch drag camera orbit/look, pinch zoom, context-sensitive interact/build/drive buttons, and graphics/camera mode switcher.
- **Android Build**: IL2CPP ARM64, Minimum API Level 26 (Android 8.0), Target API Level 35, Gradle AAB/APK export pipeline.
