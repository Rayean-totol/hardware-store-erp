import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import { api } from './api';
import { useI18n, type Lang } from '../i18n';

export interface Me {
  user: { id: number; username: string; fullName: string; role: string; branchId: number | null; language: string; mustChangePassword: boolean };
  permissions: string[];
  company: { name: string; nameAr: string | null; vatNumber: string | null; currency: string; defaultVatRate: number; pricesIncludeVat: boolean;
    timeZone: string; businessType: string; enabledModules: string[]; hasLogo: boolean; posMode?: string; kitchenTicketAuto?: boolean };
  license: { status: string; message: string; allowsTransactions: boolean; remainingDays: number | null; expiresAt: string | null; licenseType: string | null; modules: string[] };
  version: string;
}

interface AuthCtx {
  me: Me | null;
  loading: boolean;
  refresh: () => Promise<void>;
  logout: () => Promise<void>;
  can: (perm: string) => boolean;
  mod: (module: string) => boolean;
}
const Ctx = createContext<AuthCtx | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [me, setMe] = useState<Me | null>(null);
  const [loading, setLoading] = useState(true);
  const { setLang } = useI18n();

  const refresh = useCallback(async () => {
    try {
      const m = await api.get<Me>('/auth/me');
      setMe(m);
      if (m.user.language && !localStorage.getItem('sbh.lang')) setLang(m.user.language as Lang);
    } catch {
      setMe(null);
    } finally {
      setLoading(false);
    }
  }, [setLang]);

  useEffect(() => { void refresh(); }, [refresh]);
  useEffect(() => {
    const h = () => setMe(null);
    window.addEventListener('sbh:unauthorized', h);
    return () => window.removeEventListener('sbh:unauthorized', h);
  }, []);

  const logout = useCallback(async () => {
    try { await api.post('/auth/logout'); } finally { setMe(null); }
  }, []);
  const can = useCallback((p: string) => !!me?.permissions.includes(p), [me]);
  const mod = useCallback((m: string) => !!me?.company.enabledModules.includes(m), [me]);
  return <Ctx.Provider value={{ me, loading, refresh, logout, can, mod }}>{children}</Ctx.Provider>;
}

export function useAuth() {
  const c = useContext(Ctx);
  if (!c) throw new Error('AuthProvider missing');
  return c;
}
