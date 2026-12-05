export type Theme = 'light' | 'dark';
export function initialTheme(): Theme {
  const s = localStorage.getItem('sbh.theme');
  if (s === 'light' || s === 'dark') return s;
  return window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
}
export function applyTheme(t: Theme) {
  document.documentElement.dataset.theme = t;
  localStorage.setItem('sbh.theme', t);
}
