import type { Metadata } from 'next';
import './globals.css';

export const metadata: Metadata = {
  title: 'Civil Empire — LiveOps Admin Dashboard',
  description: 'Server-authoritative economy, land, contract, and anti-cheat console for Civil Empire',
};

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="en">
      <body className="min-h-screen antialiased">{children}</body>
    </html>
  );
}
