import type { CapacitorConfig } from '@capacitor/cli';

// Android shell around the static export in out/ (built with NEXT_PUBLIC_BASE_PATH empty).
// The app ID is new: an APK with this ID installs alongside any other copy and does not update one.
const config: CapacitorConfig = {
  appId: 'com.alqureshi.hardwareerp',
  appName: 'Al Qureshi Hardware ERP Pro',
  webDir: 'out',
  android: {
    allowMixedContent: false,
  },
};

export default config;
