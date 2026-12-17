# CIVIL EMPIRE — Local Development, Cloud Integrations & Android Release Guide

## 1. Starting the Authoritative NestJS Backend
```powershell
cd e:\UnityProjects\CivilEmpire\Backend
copy .env.example .env
npm run build
npm test
npm start
```
- **PostgreSQL 19**: Set `USE_POSTGRES=true` and `DATABASE_URL=postgresql://postgres:<password>@127.0.0.1:5432/civil_empire` in `.env` after creating database `civil_empire`.
- **Redis & BullMQ**: Set `REDIS_URL=redis://127.0.0.1:6379` and `ENABLE_BULLMQ=true` to run scheduled EMI/salary/rental jobs via Redis. When Redis is offline, `RedisCacheService` falls back gracefully to in-memory TTL caching.

## 2. Starting the Next.js Admin Dashboard
```powershell
cd e:\UnityProjects\CivilEmpire\AdminDashboard
npm run build
npm run dev
```
Open `http://127.0.0.1:3001` to inspect live player balances, freeze/unfreeze accounts, grant compensation, inspect land deeds/permits, and audit anti-cheat alerts.

## 3. Optional Production SDK Hooks in Unity
The Unity client ships ready to play & test immediately and provides compile-time hooks for external third-party SDK packages:
- **Photon Fusion**: Import Photon Fusion 2 SDK and add `FUSION_WEAVER` to Scripting Define Symbols (`MultiplayerManager.cs`).
- **Firebase Auth & FCM**: Import `FirebaseAuth.unitypackage` / `FirebaseMessaging.unitypackage` and pass the Firebase ID token into `BackendApiClient.AuthenticateGuestOrFirebase(...)`.
- **Google AdMob**: Import Google Mobile Ads Unity Plugin, add `ADMOB_ENABLED` define symbol, and configure your Android App ID & Rewarded Ad Unit ID on `RewardedAdsService`.

## 4. Android APK / AAB Release Build
1. In Unity Editor, use **CivilEmpire -> 2. Configure Android Release PlayerSettings** (sets IL2CPP, ARM64, API Level 26+, Landscape orientation, package `com.civilempire.simulator`).
2. Switch Build Target to **Android** (`File -> Build Profiles -> Android`).
3. For Google Play Store release `.aab`, enable **Build App Bundle (Google Play)** and assign your release keystore in **Project Settings -> Player -> Publishing Settings**.
