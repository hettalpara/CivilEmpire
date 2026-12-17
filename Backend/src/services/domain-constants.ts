export interface BankConfig {
  bankId: string;
  bankName: string;
  annualInterestRatePercent: number;
  maxLoanAmount: number;
  maxTenorMonths: number;
  minCreditScore: number;
}

export const SIX_BANKS: BankConfig[] = [
  { bankId: 'apex_civic', bankName: 'Apex Civic Bank', annualInterestRatePercent: 6.5, maxLoanAmount: 250000, maxTenorMonths: 36, minCreditScore: 550 },
  { bankId: 'meridian_trade', bankName: 'Meridian Trade Trust', annualInterestRatePercent: 8.2, maxLoanAmount: 750000, maxTenorMonths: 48, minCreditScore: 620 },
  { bankId: 'ironclad_industrial', bankName: 'Ironclad Industrial Finance', annualInterestRatePercent: 9.5, maxLoanAmount: 1200000, maxTenorMonths: 60, minCreditScore: 650 },
  { bankId: 'vertex_micro', bankName: 'Vertex MicroCredit', annualInterestRatePercent: 12.8, maxLoanAmount: 80000, maxTenorMonths: 12, minCreditScore: 450 },
  { bankId: 'sovereign_guild', bankName: 'Sovereign Infrastructure Guild', annualInterestRatePercent: 5.4, maxLoanAmount: 3500000, maxTenorMonths: 72, minCreditScore: 760 },
  { bankId: 'horizon_coop', bankName: 'Horizon Cooperative Savings', annualInterestRatePercent: 7.1, maxLoanAmount: 160000, maxTenorMonths: 24, minCreditScore: 500 },
];

export const BASE_MATERIAL_PRICES: Record<string, number> = {
  Cement: 12,
  Sand: 28,
  Aggregate: 34,
  Steel: 95,
  Bricks: 140,
  Wood: 68,
  Glass: 115,
  Tiles: 48,
  Pipes: 54,
  Wires: 62,
  Paint: 42,
  Concrete: 85,
};

export function calculateMonthlyEmi(principal: number, annualRatePercent: number, months: number): number {
  if (principal <= 0 || months <= 0) return 0;
  if (annualRatePercent <= 0) return Math.round((principal / months) * 100) / 100;
  const r = annualRatePercent / 12 / 100;
  const factor = Math.pow(1 + r, months);
  return Math.round((principal * (r * factor)) / (factor - 1) * 100) / 100;
}
