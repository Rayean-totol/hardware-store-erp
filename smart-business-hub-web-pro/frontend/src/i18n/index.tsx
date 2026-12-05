import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import en, { type MessageKey } from './en';
import ar from './ar';
import bn from './bn';

export type Lang = 'en' | 'ar' | 'bn';
export const dictionaries: Record<Lang, Record<MessageKey, string>> = { en, ar, bn };
export const languages: { code: Lang; label: string }[] = [
  { code: 'en', label: 'English' },
  { code: 'ar', label: 'العربية' },
  { code: 'bn', label: 'বাংলা' },
];

export type TFn = (key: MessageKey, vars?: Record<string, string | number>) => string;

export function translate(lang: Lang, key: MessageKey, vars?: Record<string, string | number>): string {
  let s = dictionaries[lang][key] ?? en[key] ?? key;
  if (vars) for (const [k, v] of Object.entries(vars)) s = s.split(`{${k}}`).join(String(v));
  return s;
}

/** Translate a dynamic key (e.g. 'bt.' + type) with a fallback when the key does not exist. */
export function tKey(t: TFn, key: string, fallback?: string): string {
  return key in en ? t(key as MessageKey) : fallback ?? key;
}

interface I18nCtx { lang: Lang; dir: 'ltr' | 'rtl'; t: TFn; setLang: (l: Lang) => void }
const Ctx = createContext<I18nCtx | null>(null);

function initialLang(): Lang {
  const saved = localStorage.getItem('sbh.lang');
  if (saved === 'en' || saved === 'ar' || saved === 'bn') return saved;
  const nav = navigator.language.slice(0, 2);
  return nav === 'ar' || nav === 'bn' ? nav : 'en';
}

export function I18nProvider({ children }: { children: ReactNode }) {
  const [lang, setLangState] = useState<Lang>(initialLang);
  const dir = lang === 'ar' ? 'rtl' : 'ltr';
  useEffect(() => {
    document.documentElement.lang = lang;
    document.documentElement.dir = dir;
    localStorage.setItem('sbh.lang', lang);
  }, [lang, dir]);
  const t = useCallback<TFn>((key, vars) => translate(lang, key, vars), [lang]);
  const value = useMemo(() => ({ lang, dir: dir as 'ltr' | 'rtl', t, setLang: setLangState }), [lang, dir, t]);
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useI18n() {
  const c = useContext(Ctx);
  if (!c) throw new Error('I18nProvider missing');
  return c;
}

/** Picks the product/party name in the active language, falling back to English. */
export function localName(lang: Lang, o: { nameEn?: string | null; name?: string | null; nameAr?: string | null; nameBn?: string | null } | null | undefined): string {
  if (!o) return '';
  const base = o.nameEn ?? o.name ?? '';
  if (lang === 'ar' && o.nameAr) return o.nameAr;
  if (lang === 'bn' && o.nameBn) return o.nameBn;
  return base;
}
