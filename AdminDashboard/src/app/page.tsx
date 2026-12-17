'use client';

import React, { useCallback, useEffect, useState } from 'react';

interface OverviewStats {
  totalPlayers: number;
  frozenPlayers: number;
  totalPlots: number;
  ownedPlots: number;
  activeContracts: number;
  antiCheatAlerts: number;
  redisConnected: boolean;
  banksCount: number;
  materialsCount: number;
}

interface PlayerRow {
  id: string;
  username: string;
  role: string;
  gameMode: string;
  cashBalance: number;
  creditScore: number;
  xp: number;
  unlockedWorkerSlots: number;
  companyTier: string;
  isFrozen: boolean;
}

interface PlotRow {
  plotId: string;
  displayName: string;
  zone: string;
  price: number;
  maxFloors: number;
  ownerId: string | null;
  deedId: string | null;
  permitStatus: string;
  inspectionStatus: string;
}

interface AntiCheatRow {
  id: string;
  playerId: string;
  eventType: string;
  severity: string;
  details: string;
  createdAt: string;
}

const API_BASE = process.env.NEXT_PUBLIC_BACKEND_URL || 'http://127.0.0.1:4000/api/v1/admin';
const ADMIN_KEY = process.env.NEXT_PUBLIC_ADMIN_KEY || 'civil-empire-admin-2026';

export default function AdminDashboardPage() {
  const [overview, setOverview] = useState<OverviewStats | null>(null);
  const [players, setPlayers] = useState<PlayerRow[]>([]);
  const [plots, setPlots] = useState<PlotRow[]>([]);
  const [alerts, setAlerts] = useState<AntiCheatRow[]>([]);
  const [error, setError] = useState<string>('');
  const [loading, setLoading] = useState<boolean>(true);

  const loadAll = useCallback(async () => {
    setLoading(true);
    setError('');
    try {
      const headers = { 'x-admin-key': ADMIN_KEY };
      const [ovRes, plRes, ptRes, acRes] = await Promise.all([
        fetch(`${API_BASE}/overview`, { headers }),
        fetch(`${API_BASE}/players`, { headers }),
        fetch(`${API_BASE}/plots`, { headers }),
        fetch(`${API_BASE}/anti-cheat`, { headers }),
      ]);
      if (!ovRes.ok) throw new Error(`Backend HTTP ${ovRes.status}`);
      setOverview(await ovRes.json());
      setPlayers(await plRes.json());
      setPlots(await ptRes.json());
      setAlerts(await acRes.json());
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Unable to reach NestJS backend at ' + API_BASE);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadAll();
  }, [loadAll]);

  const toggleFreeze = async (player: PlayerRow) => {
    await fetch(`${API_BASE}/players/${player.id}/freeze`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'x-admin-key': ADMIN_KEY },
      body: JSON.stringify({ frozen: !player.isFrozen }),
    });
    await loadAll();
  };

  const grantCash = async (playerId: string, amount: number) => {
    await fetch(`${API_BASE}/players/${playerId}/grant`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'x-admin-key': ADMIN_KEY },
      body: JSON.stringify({ amount }),
    });
    await loadAll();
  };

  return (
    <main className="mx-auto max-w-7xl px-6 py-8">
      <header className="mb-8 flex flex-wrap items-center justify-between gap-4 border-b border-slate-800 pb-6">
        <div>
          <h1 className="text-3xl font-bold tracking-tight text-amber-400">CIVIL EMPIRE — LiveOps Admin</h1>
          <p className="mt-1 text-sm text-slate-400">
            Authoritative Economy, Land Registry, Contracts, and Anti-Cheat Telemetry ({API_BASE})
          </p>
        </div>
        <button
          onClick={loadAll}
          className="rounded-lg bg-amber-500 px-4 py-2 text-sm font-semibold text-slate-950 hover:bg-amber-400"
        >
          {loading ? 'Refreshing...' : 'Refresh Telemetry'}
        </button>
      </header>

      {error && (
        <div className="mb-6 rounded-lg border border-rose-500/40 bg-rose-950/50 px-4 py-3 text-sm text-rose-200">
          Backend offline or unreachable: {error}. Start NestJS server (`npm start` in `Backend/`) to stream live data.
        </div>
      )}

      {overview && (
        <section className="mb-8 grid grid-cols-2 gap-4 sm:grid-cols-3 lg:grid-cols-6">
          <StatCard label="Players" value={String(overview.totalPlayers)} />
          <StatCard label="Frozen" value={String(overview.frozenPlayers)} accent="text-rose-400" />
          <StatCard label="Plots Owned" value={`${overview.ownedPlots}/${overview.totalPlots}`} accent="text-emerald-400" />
          <StatCard label="Contracts" value={String(overview.activeContracts)} />
          <StatCard label="Anti-Cheat Flags" value={String(overview.antiCheatAlerts)} accent="text-amber-400" />
          <StatCard label="Redis Cache" value={overview.redisConnected ? 'LIVE' : 'FALLBACK'} accent="text-sky-400" />
        </section>
      )}

      <div className="grid gap-8 lg:grid-cols-2">
        <section className="rounded-xl border border-slate-800 bg-slate-900/70 p-5">
          <h2 className="mb-4 text-lg font-semibold text-slate-100">Players & Authoritative Balances</h2>
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead className="border-b border-slate-800 text-xs uppercase text-slate-400">
                <tr>
                  <th className="py-2">User</th>
                  <th className="py-2">Cash</th>
                  <th className="py-2">Credit</th>
                  <th className="py-2">Slots</th>
                  <th className="py-2">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-800/70">
                {players.map((p) => (
                  <tr key={p.id}>
                    <td className="py-2.5 font-medium">
                      {p.username}{' '}
                      {p.isFrozen && <span className="ml-1 rounded bg-rose-900/80 px-1.5 py-0.5 text-xs text-rose-200">FROZEN</span>}
                    </td>
                    <td className="py-2.5">${p.cashBalance.toLocaleString()}</td>
                    <td className="py-2.5">{p.creditScore}</td>
                    <td className="py-2.5">{p.unlockedWorkerSlots}/12</td>
                    <td className="flex gap-2 py-2.5">
                      <button
                        onClick={() => grantCash(p.id, 10000)}
                        className="rounded bg-emerald-700 px-2.5 py-1 text-xs font-medium hover:bg-emerald-600"
                      >
                        +$10k
                      </button>
                      <button
                        onClick={() => toggleFreeze(p)}
                        className="rounded bg-rose-700 px-2.5 py-1 text-xs font-medium hover:bg-rose-600"
                      >
                        {p.isFrozen ? 'Unfreeze' : 'Freeze'}
                      </button>
                    </td>
                  </tr>
                ))}
                {players.length === 0 && (
                  <tr>
                    <td colSpan={5} className="py-4 text-center text-slate-500">
                      No players authenticated yet.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </section>

        <section className="rounded-xl border border-slate-800 bg-slate-900/70 p-5">
          <h2 className="mb-4 text-lg font-semibold text-slate-100">Anti-Cheat Security Events</h2>
          <div className="space-y-3">
            {alerts.map((a) => (
              <div key={a.id} className="rounded-lg border border-slate-800 bg-slate-950/70 p-3 text-sm">
                <div className="flex items-center justify-between">
                  <span className="font-semibold text-amber-300">{a.eventType}</span>
                  <span className="rounded bg-rose-900/70 px-2 py-0.5 text-xs text-rose-200">{a.severity}</span>
                </div>
                <p className="mt-1 text-xs text-slate-300">{a.details}</p>
                <p className="mt-1 text-[11px] text-slate-500">Player: {a.playerId}</p>
              </div>
            ))}
            {alerts.length === 0 && <p className="text-sm text-slate-500">No anti-cheat anomalies recorded.</p>}
          </div>
        </section>
      </div>

      <section className="mt-8 rounded-xl border border-slate-800 bg-slate-900/70 p-5">
        <h2 className="mb-4 text-lg font-semibold text-slate-100">City Land Registry & Construction Permits</h2>
        <div className="overflow-x-auto">
          <table className="w-full text-left text-sm">
            <thead className="border-b border-slate-800 text-xs uppercase text-slate-400">
              <tr>
                <th className="py-2">Plot ID</th>
                <th className="py-2">District</th>
                <th className="py-2">Zone</th>
                <th className="py-2">Price</th>
                <th className="py-2">Owner / Deed</th>
                <th className="py-2">Permit / Inspection</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-800/70">
              {plots.map((pt) => (
                <tr key={pt.plotId}>
                  <td className="py-2.5 font-mono text-xs">{pt.plotId}</td>
                  <td className="py-2.5">{pt.displayName}</td>
                  <td className="py-2.5">{pt.zone}</td>
                  <td className="py-2.5">${pt.price.toLocaleString()}</td>
                  <td className="py-2.5">{pt.deedId ? `${pt.ownerId} (${pt.deedId})` : 'Available'}</td>
                  <td className="py-2.5">{pt.permitStatus} / {pt.inspectionStatus}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </main>
  );
}

function StatCard({ label, value, accent = 'text-slate-100' }: { label: string; value: string; accent?: string }) {
  return (
    <div className="rounded-xl border border-slate-800 bg-slate-900/80 p-4">
      <div className="text-xs uppercase tracking-wider text-slate-400">{label}</div>
      <div className={`mt-1 text-2xl font-bold ${accent}`}>{value}</div>
    </div>
  );
}
