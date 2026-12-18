# CIVIL EMPIRE — GOOGLE PLAY STORE RELEASE PACKAGE & SUBMISSION CHECKLIST

**Package ID (`applicationId`)**: `com.civilempire.simulator`  
**Version Name**: `1.0.0` | **Version Code**: `1`  
**Min SDK**: `26` (Android 8.0 Oreo) | **Target SDK**: `36` (Android 16; meets Google Play API 35+ policy)  
**Architecture**: `ARM64` (`IL2CPP`) | **Orientation**: Landscape (`AutoRotation` Landscape Left + Right)  
**Submission Note**: **DO NOT submit automatically.** Review and attach your private release keystore + live HTTPS domain + Privacy Policy URL before uploading `.aab` to Google Play Console.

---

## 1. Store Listing Copy

- **App Title** (`<= 30 chars`): `Civil Empire` (12 chars)
- **Short Description** (`<= 80 chars`): `Build cities, design 3D buildings, manage crews & bid online with real players.` (79 chars)
- **Full Description** (`<= 4,000 chars`):

> Become an urban developer and master civil engineer in **Civil Empire** — a 3D construction, real-estate, and business simulation built for mobile.
>
> **EXPLORE & ACQUIRE REAL ESTATE**
> Walk or sprint through a 3D multi-district city with First-Person and Third-Person cameras. Inspect available Residential, Commercial, Industrial, Agricultural, and Mixed-Use plots, compare zoning rules, and collect fictional in-game Ownership Certificates.
>
> **2D FLOOR PLAN TO 3D ARCHITECTURE**
> Switch seamlessly between a grid-based 2D Floor Plan CAD Designer and a live 3D Building Preview. Draw exterior and partition walls, place doors, windows, columns, beams, balconies, and multi-floor staircases, customize materials, and validate setbacks & floor area ratios.
>
> **REALISTIC 10-STAGE CONSTRUCTION**
> Progress from Site Preparation and Excavation through Foundation concrete pouring, Steel Reinforcement, Structural Framework, Brickwork, Roofing, Electrical & Plumbing, Plastering, Finishing, and Final Inspection — watching your 3D structure rise step by step.
>
> **WORKERS, SUPPLIES, BANKING & PERMITS**
> Hire NPC tradespeople or connect online to bid on jobs and collaborate with real players. Manage supplier deliveries with cement trucks and excavators, finance expansions with fictional in-game loans, and submit blueprints for municipal permit inspections.
>
> **COOPERATIVE MULTIPLAYER & COMPANIES**
> Create or join construction companies, coordinate teammates on shared co-op sites, trade surplus materials or rent machinery securely, manage friends, and chat in real time.
>
> **OFFLINE CAREER & SANDBOX PLAY**
> Play full single-player Career and Sandbox modes anytime offline, with clear online `[LIVE BACKEND]` vs `[SIMULATED]` status separation.
>
> *Disclaimer: All properties, certificates, loans, companies, and building permits inside Civil Empire are fictional gameplay mechanics only and do not represent real-world legal, financial, or government documents.*

---

## 2. Visual Store Assets Ready on Disk

- **High-Res App Icon (1024x1024 PNG)**: [CivilEmpire_AppIcon.png](file:///E:/UnityProjects/CivilEmpire/Assets/CivilEmpire/Art/UI/CivilEmpire_AppIcon.png)
- **Play Store Feature Graphic (1024x500 PNG)**: [CivilEmpire_FeatureGraphic.png](file:///E:/UnityProjects/CivilEmpire/Documentation/PlayStore/CivilEmpire_FeatureGraphic.png)
- **Splash Screen (1920x1080 PNG)**: [CivilEmpire_Splash.png](file:///E:/UnityProjects/CivilEmpire/Assets/CivilEmpire/Art/UI/CivilEmpire_Splash.png)
- **Gameplay Screenshots (1920x1080 Landscape PNGs)**:
  1. [01_CityExploration.png](file:///E:/UnityProjects/CivilEmpire/Documentation/PlayStore/Screenshots/01_CityExploration.png)
  2. [02_LandMarketplace.png](file:///E:/UnityProjects/CivilEmpire/Documentation/PlayStore/Screenshots/02_LandMarketplace.png)
  3. [03_ArchitectureStudio.png](file:///E:/UnityProjects/CivilEmpire/Documentation/PlayStore/Screenshots/03_ArchitectureStudio.png)
  4. [04_MultiplayerSocialCoop.png](file:///E:/UnityProjects/CivilEmpire/Documentation/PlayStore/Screenshots/04_MultiplayerSocialCoop.png)

---

## 3. Privacy Policy Requirements (Mandatory Before Publishing)

Host an HTTPS Privacy Policy page at your official studio domain (and link it in Google Play Console → *App content → Privacy policy*). Ensure it explicitly discloses:
1. **Controller Identity & Contact Email**: Studio legal entity name (`CivilEmpireStudios` or registered business name) and a monitored support/privacy email address.
2. **Data Collected**:
   - Account identifiers (email address, username, player ID, salted scrypt password hash, session token IDs) when registering for online multiplayer.
   - Optional guest device identifier / username when entering online guest mode (local offline Career saves remain solely on device in `Application.persistentDataPath`).
   - Gameplay state & social data: fictional company membership, friend requests, block lists, moderation chat reports, and multiplayer messages.
   - Optional Google AdMob rewarded ad tokens if `ADMOB_ENABLED` is enabled in future builds.
3. **Security & Retention**: HTTPS/WSS transport encryption in transit; PostgreSQL persistence at rest; right to request account deletion (must also provide an in-game or web Account Deletion URL per Google Play policy).
4. **No Real Financial / Legal Claims**: Clear notice that currency, loans, land deeds, and certificates are virtual in-game items with zero monetary value.

---

## 4. Google Play Data Safety Form Reference

| Category | Collected? | Shared? | Purpose | Security / User Control |
|---|---|---|---|---|
| **Email address** | Yes (if registering online) | No | Account management & multiplayer auth | Encrypted in transit (HTTPS/WSS); user-deletable |
| **User IDs / Usernames** | Yes (online players) | Shown in multiplayer/chat/trading | App functionality, social & co-op | Account deletion flow required for Play submission |
| **In-app messages (Chat)** | Yes (online chat) | Visible to recipients/room/company | Multiplayer communication & abuse reports | Moderated via `chat_reports` & player blocking |
| **App activity / game progress** | Yes | Leaderboards/companies/marketplaces | Core multiplayer & anti-cheat logs | Server-authoritative PostgreSQL storage |
| **Device or other IDs** | Conditional (guest deviceId / AdMob ID if `ADMOB_ENABLED`) | AdMob only if ads enabled | Guest session continuity / rewarded slots | Optional; `ADMOB_ENABLED` currently disabled |
| **Financial info (real money)** | **No** | **No** | N/A (virtual currency only, no real IAP) | No real-money payments collected |

---

## 5. Content Rating Guidance (IARC Questionnaire)

- **Category**: Game (Simulation)
- **Target Age**: Likely **PEGI 3 / ESRB E (Everyone)** or **PEGI 7 / E** depending on unrestricted player-to-player text chat:
  - Violence / Gore / Sexual Content / Profanity: **None**.
  - Simulated Gambling: **None**.
  - **User Interaction**: Includes **unfiltered / live player-to-player text chat** (`Private`, `Company`, `CoopProject`, `Session`) with block/report tools -> disclose *"Users Interact"* interactive element cleanly in Play Console.
  - Digital Purchases: **None** (no real-money IAP configured).

---

## 6. App Signing & Pre-Release Checklist

- [ ] Generate or obtain a private upload/release `.keystore` / `.jks` file (keep outside Git; **never commit passwords**).
- [ ] In Unity **Project Settings → Player → Android → Publishing Settings**, select Custom Keystore, set Alias, and enter Keystore/Key passwords in memory before clicking Build App Bundle.
- [ ] Enroll in **Google Play App Signing** (`Play Console → Setup → App signing`) when uploading the signed `.aab`.
- [ ] Update `BackendApiClient.ProdPlaceholderApiUrl` (or runtime Server URL) to your live HTTPS/WSS backend domain and verify TLS certificate + PostgreSQL + Redis + `/api/v1/health`.
- [ ] Host Privacy Policy & Account Deletion web URLs on HTTPS and paste into Google Play Console.
- [ ] Install and test the built APK on at least one physical low-end (3–4 GB RAM) and one mid/high-end Android ARM64 device across all offline + live multiplayer flows.
