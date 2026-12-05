import { Suspense, type ReactNode } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { I18nProvider, useI18n } from './i18n';
import { AuthProvider, useAuth } from './lib/auth';
import { PrintProvider, ToastProvider, Alert } from './components/ui';
import Layout from './components/Layout';
import { Login, Setup, ForcePasswordChange, useSetupStatus } from './pages/Auth';
import Dashboard from './pages/Dashboard';
import { pageRoutes } from './routes';

function Gate() {
  const { t } = useI18n();
  const { me, loading, refresh, can } = useAuth();
  const setup = useSetupStatus();
  if (setup.err) return <div className="auth-page"><Alert kind="err">{t('offline')}: {setup.err}</Alert></div>;
  if (loading || !setup.status) return <div className="empty">{t('loading')}</div>;
  if (setup.status.needsSetup) return <Setup onDone={() => { void setup.reload(); void refresh(); }} />;
  if (!me) return <Login />;
  if (me.user.mustChangePassword) return <ForcePasswordChange />;
  const guard = (perm: string | undefined, el: ReactNode) => (!perm || can(perm) ? el : <Alert kind="warn">403</Alert>);
  return (
    <Suspense fallback={<div className="empty">{t('loading')}</div>}>
      <Routes>
        <Route element={<Layout />}>
          <Route index element={can('dashboard.view') ? <Dashboard /> : can('pos.sell') ? <Navigate to="/pos" replace /> : <Navigate to="/profile" replace />} />
          {pageRoutes.map((r) => <Route key={r.path} path={r.path} element={guard(r.perm, <r.el />)} />)}
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    </Suspense>
  );
}

export default function App() {
  return (
    <I18nProvider>
      <ToastProvider>
        <PrintProvider>
          <BrowserRouter>
            <AuthProvider><Gate /></AuthProvider>
          </BrowserRouter>
        </PrintProvider>
      </ToastProvider>
    </I18nProvider>
  );
}
