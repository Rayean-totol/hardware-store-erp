// Content of the printable manuals. Screenshots come from the real application (synthetic test data).
module.exports = ({ img }) => {
  const L = {
    en: { version: 'Version', product: 'Product ID', contents: 'Contents', shots: 'Screenshots were taken from the real application with sample test data ("Test Cafe"). Diagrams marked "Illustrative diagram" are drawings, not screenshots.' },
    ar: { version: 'الإصدار', product: 'رمز المنتج', contents: 'المحتويات', shots: 'الصور مأخوذة من التطبيق الفعلي ببيانات تجريبية ("Test Cafe"). الرسوم المعلَّمة بـ "رسم توضيحي" ليست لقطات شاشة.' },
    bn: { version: 'ভার্সন', product: 'প্রোডাক্ট আইডি', contents: 'সূচিপত্র', shots: 'স্ক্রিনশটগুলো আসল অ্যাপ্লিকেশন থেকে নেওয়া, নমুনা টেস্ট ডেটা ("Test Cafe") দিয়ে। "উদাহরণমূলক ডায়াগ্রাম" লেখা ছবিগুলো আঁকা, স্ক্রিনশট নয়।' },
  };

  // ---------------------------------------------------------------- shared diagrams (illustrative)
  const flowEn = `<div class="diagram"><div class="lbl">Illustrative diagram</div><div class="flow">
    <div class="box">Customer installs <b>SmartBusinessHubWebPro-Setup.exe</b></div><div class="arrow">→</div>
    <div class="box">Customer sends the <b>Installation ID</b></div><div class="arrow">→</div>
    <div class="box owner">Owner issues a signed <b>.slmlic</b> in Smart License Manager Pro (private key stays here)</div><div class="arrow">→</div>
    <div class="box">Customer activates under <b>Administration → License</b></div></div></div>`;
  const flowAr = `<div class="diagram"><div class="lbl">رسم توضيحي</div><div class="flow">
    <div class="box">يثبّت العميل <b>ملف الإعداد</b></div><div class="arrow">←</div>
    <div class="box">يرسل العميل <b>رقم التثبيت</b></div><div class="arrow">←</div>
    <div class="box owner">يصدر المورّد ترخيص <b>.slmlic</b> موقّعًا</div><div class="arrow">←</div>
    <div class="box">يفعّل العميل الترخيص من <b>الإدارة ← الترخيص</b></div></div></div>`;
  const flowBn = `<div class="diagram"><div class="lbl">উদাহরণমূলক ডায়াগ্রাম</div><div class="flow">
    <div class="box">গ্রাহক <b>Setup.exe</b> ইনস্টল করেন</div><div class="arrow">→</div>
    <div class="box">গ্রাহক <b>Installation ID</b> পাঠান</div><div class="arrow">→</div>
    <div class="box owner">আপনি Smart License Manager Pro-তে সাইন করা <b>.slmlic</b> তৈরি করেন (প্রাইভেট কী আপনার কাছেই থাকে)</div><div class="arrow">→</div>
    <div class="box">গ্রাহক <b>Administration → License</b>-এ অ্যাক্টিভেট করেন</div></div></div>`;

  // ================================================================ A. Software Owner Distribution Guide (EN)
  const ownerEn = {
    lang: 'en', file: 'A-Software-Owner-Distribution-Guide-EN.pdf', labels: L.en, footer: 'Software Owner Distribution Guide · CONFIDENTIAL: for the software owner only',
    title: 'Software Owner Distribution Guide', subtitle: 'Preparing the customer installer, registering customers, issuing and renewing licenses, protecting the signing key', audience: 'For the software owner (vendor) only — do not give to customers',
    sections: [
      { h: 'What the customer receives, and what stays with you', body: `
        ${flowEn}
        <table><tr><th>Customer receives</th><th>Stays with the software owner — never distribute</th></tr>
        <tr><td><ul><li><code>SmartBusinessHubWebPro-1.1.0-Setup.exe</code> and its SHA-256 checksum</li><li>Customer Installation Guide and Customer Daily User Manual (English / Arabic)</li><li>Their own signed license file (<code>.slmlic</code>)</li></ul></td>
        <td><ul><li>Smart License Manager Pro (SLM) and its database</li><li>The <b>private signing key</b></li><li>This guide</li><li>The source code and build tools</li></ul></td></tr></table>
        <p>The installer already contains your <b>public</b> verification key for product <b>SBH-001</b> (SLM key ID <code>D9DE3101BB99BC6A</code>). Customers never copy keys, open CMD or PowerShell, or configure PostgreSQL.</p>
        <div class="danger"><b>Never</b> send the private key, SLM, or an SLM backup to a customer, and never put the private key in the installer folder. The build script refuses to build when a key file contains <code>PRIVATE KEY</code>.</div>` },
      { h: 'Prepare the customer installer', body: `
        <h3>Option 1 — use the delivered installer</h3>
        <p>Use <code>SmartBusinessHubWebPro-1.1.0-Setup.exe</code> as delivered. Before sending it, check the checksum:</p>
        <ol><li>On your PC, open PowerShell in the download folder and run <code>Get-FileHash .\\SmartBusinessHubWebPro-1.1.0-Setup.exe</code>.</li>
        <li>Compare the result with the value in <code>SmartBusinessHubWebPro-1.1.0-Setup.exe.sha256</code>. Send both files to the customer.</li></ol>
        <h3>Option 2 — build it yourself</h3>
        <ol><li>On a build PC with .NET 8 SDK, Node.js 20 and NSIS 3: run <code>installer/build-installer.sh</code> (Linux) or <code>installer\\build-installer.ps1</code> (Windows).</li>
        <li>The script embeds <code>installer/vendor-publickey.pem</code> (your public key) and prints its key ID. It must be <code>D9DE3101BB99BC6A</code>.</li>
        <li>Optional: place <code>vc_redist.x64.exe</code> from Microsoft in <code>installer/redist/</code> so setup installs the Visual C++ runtime when it is missing.</li>
        <li>Output: <code>artifacts/SmartBusinessHubWebPro-&lt;version&gt;-Setup.exe</code> and <code>.sha256</code>.</li></ol>
        <div class="note">If you ever change your SLM signing key, replace <code>installer/vendor-publickey.pem</code> with the new <b>public</b> key, rebuild, and re-issue licenses: licenses signed with the old key are refused by the new build, and the error names both key IDs.</div>` },
      { h: 'Register a customer and collect the Installation ID', body: `
        <ol><li>In SLM, open <b>Customers</b> and add the customer (company, contact, phone, email). SLM assigns a customer code (for example <code>C000012</code>); this code appears on the customer's License page.</li>
        <li>Send the customer the installer and the <b>Customer Installation Guide</b>.</li>
        <li>After installing, the customer opens <b>Administration → License</b> and sends you the <b>Installation ID</b> (format <code>XXXX-XXXX-XXXX-XXXX-XXXX-XXXX</code>). A <b>Copy</b> button is next to it.</li></ol>
        ${img('03-license-not-activated.png', 'License page before activation: Installation ID and activation box (real application, test data).')}
        <p>Each new server PC generates its own Installation ID. Phones, tablets and other PCs that use the server through the browser do <b>not</b> need their own license; they count against the license's device limit.</p>` },
      { h: 'Generate and distribute a signed license', body: `
        <ol><li>In SLM <b>Products</b>, make sure product code <b>SBH-001</b> exists. Its Modules field lists the modules you sell, e.g. <code>pos, sales, quotations, purchases, inventory, accounting</code>; <code>*</code> or an empty field means all modules.</li>
        <li>Open <b>Generate License</b>: choose the customer and product SBH-001.</li>
        <li><b>Device ID</b>: paste the customer's Installation ID. This binds the license to that server PC (recommended). Leaving it empty creates an unbound license that works on any installation.</li>
        <li><b>License type</b>:
          <table><tr><th>Type</th><th>Use</th></tr>
          <tr><td>Trial (1, 7 or 15 days)</td><td>Evaluation. After expiry the data stays readable; new transactions are blocked.</td></tr>
          <tr><td>Monthly (1, 3, 6 months)</td><td>Subscriptions. Renew each period with a new license.</td></tr>
          <tr><td>Annual (1 year)</td><td>Yearly subscription.</td></tr>
          <tr><td>Lifetime</td><td>Never expires (no expiry date in the license).</td></tr></table></li>
        <li><b>Limits</b>: users, branches and devices (browsers/phones/PCs). SLM's default device limit is 1 — set it to the number of devices the customer will use.</li>
        <li><b>Grace days</b>: days after expiry during which work continues with a warning.</li>
        <li>Save the <code>.slmlic</code> file and send it to the customer (email or USB). The file is signed; it cannot be edited without breaking the signature.</li></ol>
        <div class="note">License checks run on the server, offline, on every business transaction. Hiding or editing buttons in the browser cannot bypass them.</div>` },
      { h: 'Activation, renewal and upgrades', body: `
        <h3>Activation</h3><p>The customer uploads the <code>.slmlic</code> file or pastes its text under <b>Administration → License</b> and clicks <b>Activate</b>. The page then shows the customer code, type, expiry, modules and limits.</p>
        ${img('04-license-active.png', 'License page after activation (real application, test license).')}
        <h3>Renewal (no reinstall)</h3><p>Issue a new license for the same Installation ID (SLM <b>Renew</b> or a new license). The customer activates it on the same page. Services keep running; no data changes.</p>
        <h3>When a license expires</h3><p>After the grace days, the system becomes <b>read-only</b>: users can sign in, view and print all history, run reports, export and back up. New sales, purchases and other transactions are blocked until a new license is activated. <b>No data is deleted.</b></p>
        <h3>Software upgrades</h3><p>Send the new setup file. The customer runs it on the server PC; it keeps the database, users, settings, Installation ID and activation, and takes an automatic pre-upgrade backup before any database change.</p>
        <h3>Moving to a new server PC</h3><p>A new PC has a new Installation ID. The customer restores a backup on the new PC; you issue a license for the new Installation ID.</p>
        <h3>Revocation</h3><p>The software works fully offline and has <b>no online revocation</b>. A license on a disconnected PC works until it expires. To limit exposure, sell monthly or annual licenses rather than lifetime ones.</p>` },
      { h: 'Protect the signing key', body: `
        <ul><li>Keep SLM and its key on a dedicated, password-protected PC with full-disk encryption (BitLocker). Do not use it for email or browsing.</li>
        <li>Keep at least two encrypted offline backups of the SLM key and database (e.g. two USB drives in different places). Without the key you cannot renew existing customers.</li>
        <li>Never put the private key in a shared folder, chat, email, cloud drive, source repository or customer installer.</li>
        <li>If the key is lost or exposed: create a new key in SLM, update <code>installer/vendor-publickey.pem</code>, rebuild the installer, and re-issue all customer licenses with the new key.</li></ul>` },
      { h: 'Checklist for each new customer', body: `
        <table><tr><th>#</th><th>Step</th><th>Done</th></tr>
        ${['Customer registered in SLM', 'Installer + checksum + Installation Guide + User Manual sent', 'Installation ID received', 'License type, limits, modules and grace days agreed', 'License generated with Device ID = Installation ID', '.slmlic sent; customer confirmed "Active"', 'Renewal date noted in your calendar'].map((x, i) => `<tr><td>${i + 1}</td><td>${x}</td><td>☐</td></tr>`).join('')}</table>` },
    ],
  };

  // ================================================================ A (Bengali): owner setup guide
  const ownerBn = {
    lang: 'bn', file: 'A-Software-Owner-Setup-Guide-BN.pdf', labels: L.bn, footer: 'সফটওয়্যার মালিকের গাইড · গোপনীয়: শুধু আপনার জন্য',
    title: 'সফটওয়্যার মালিকের সেটআপ ও ডিস্ট্রিবিউশন গাইড', subtitle: 'গ্রাহকের ইনস্টলার, গ্রাহক নিবন্ধন, লাইসেন্স তৈরি ও নবায়ন, সাইনিং কী সুরক্ষা', audience: 'শুধু সফটওয়্যার মালিকের জন্য — গ্রাহককে দেবেন না',
    sections: [
      { h: 'গ্রাহক কী পাবেন, আর কী আপনার কাছে থাকবে', body: `${flowBn}
        <table><tr><th>গ্রাহক পাবেন</th><th>শুধু আপনার কাছে থাকবে — কখনো দেবেন না</th></tr>
        <tr><td><ul><li><code>SmartBusinessHubWebPro-1.1.0-Setup.exe</code> ও তার SHA-256 চেকসাম</li><li>Customer Installation Guide ও Daily User Manual (ইংরেজি / আরবি)</li><li>তাঁর নিজের সাইন করা লাইসেন্স ফাইল (<code>.slmlic</code>)</li></ul></td>
        <td><ul><li>Smart License Manager Pro (SLM) ও তার ডাটাবেস</li><li><b>প্রাইভেট সাইনিং কী</b></li><li>এই গাইড</li><li>সোর্স কোড ও বিল্ড টুল</li></ul></td></tr></table>
        <p>ইনস্টলারে আপনার <b>পাবলিক</b> ভেরিফিকেশন কী (প্রোডাক্ট <b>SBH-001</b>, SLM key ID <code>D9DE3101BB99BC6A</code>) আগে থেকেই আছে। গ্রাহককে CMD, PowerShell, কী কপি বা PostgreSQL সেটআপ কিছুই করতে হবে না।</p>
        <div class="danger">প্রাইভেট কী, SLM বা SLM-এর ব্যাকআপ <b>কখনোই</b> গ্রাহককে পাঠাবেন না, এবং ইনস্টলার ফোল্ডারে রাখবেন না। কোনো কী ফাইলে <code>PRIVATE KEY</code> থাকলে বিল্ড স্ক্রিপ্ট ইনস্টলার বানাতে অস্বীকার করে।</div>` },
      { h: 'গ্রাহকের ইনস্টলার প্রস্তুত করা', body: `
        <ol><li>দেওয়া <code>SmartBusinessHubWebPro-1.1.0-Setup.exe</code> ব্যবহার করুন। পাঠানোর আগে PowerShell-এ <code>Get-FileHash .\\SmartBusinessHubWebPro-1.1.0-Setup.exe</code> চালিয়ে <code>.sha256</code> ফাইলের মানের সাথে মিলিয়ে নিন।</li>
        <li>নিজে বিল্ড করতে চাইলে: .NET 8 SDK, Node.js 20 ও NSIS 3 আছে এমন পিসিতে <code>installer/build-installer.sh</code> বা <code>installer\\build-installer.ps1</code> চালান। স্ক্রিপ্ট key ID দেখাবে — সেটা অবশ্যই <code>D9DE3101BB99BC6A</code> হতে হবে।</li>
        <li>ঐচ্ছিক: Microsoft-এর <code>vc_redist.x64.exe</code> ফাইলটি <code>installer/redist/</code>-এ রাখলে সেটআপ নিজেই Visual C++ runtime ইনস্টল করবে।</li></ol>
        <div class="note">সাইনিং কী বদলালে <code>installer/vendor-publickey.pem</code>-এ নতুন <b>পাবলিক</b> কী দিন, ইনস্টলার আবার বিল্ড করুন এবং সব লাইসেন্স নতুন কী দিয়ে আবার ইস্যু করুন।</div>` },
      { h: 'গ্রাহক নিবন্ধন ও Installation ID সংগ্রহ', body: `
        <ol><li>SLM-এ <b>Customers</b>-এ গ্রাহক যোগ করুন। SLM একটি গ্রাহক কোড দেবে (যেমন <code>C000012</code>)।</li>
        <li>গ্রাহককে ইনস্টলার ও Customer Installation Guide পাঠান।</li>
        <li>ইনস্টলের পর গ্রাহক <b>Administration → License</b> খুলে <b>Installation ID</b> (<code>XXXX-XXXX-XXXX-XXXX-XXXX-XXXX</code>) আপনাকে পাঠাবেন।</li></ol>
        ${img('03-license-not-activated.png', 'অ্যাক্টিভেশনের আগে License পাতা: Installation ID ও অ্যাক্টিভেশন বক্স (আসল অ্যাপ, টেস্ট ডেটা)।')}
        <p>প্রতিটি নতুন সার্ভার পিসির নিজস্ব Installation ID হয়। ব্রাউজার দিয়ে ব্যবহারকারী ফোন, ট্যাবলেট বা অন্য পিসির আলাদা লাইসেন্স লাগে না; সেগুলো ডিভাইস লিমিটে গণনা হয়।</p>` },
      { h: 'সাইন করা লাইসেন্স তৈরি ও পাঠানো', body: `
        <ol><li>SLM <b>Products</b>-এ প্রোডাক্ট কোড <b>SBH-001</b> আছে কিনা দেখুন। Modules ঘরে যেসব মডিউল বিক্রি করবেন লিখুন (যেমন <code>pos, sales, quotations, purchases, inventory, accounting</code>); <code>*</code> বা খালি মানে সব মডিউল।</li>
        <li><b>Generate License</b>: গ্রাহক ও SBH-001 বেছে নিন।</li>
        <li><b>Device ID</b>-এ গ্রাহকের Installation ID দিন (প্রস্তাবিত)। খালি রাখলে লাইসেন্স যেকোনো ইনস্টলেশনে চলবে।</li>
        <li><b>লাইসেন্সের ধরন</b>: ট্রায়াল (১/৭/১৫ দিন), মাসিক (১/৩/৬ মাস), বার্ষিক (১ বছর), লাইফটাইম (মেয়াদ নেই)।</li>
        <li><b>লিমিট</b>: ইউজার, ব্রাঞ্চ ও ডিভাইস। SLM-এ ডিফল্ট ডিভাইস লিমিট ১ — গ্রাহক যত ডিভাইস ব্যবহার করবেন তত দিন।</li>
        <li><b>Grace days</b>: মেয়াদ শেষের পর কত দিন সতর্কবার্তাসহ কাজ চলবে।</li>
        <li><code>.slmlic</code> ফাইল সেভ করে গ্রাহককে পাঠান। ফাইলটি সাইন করা; বদলালে সাইনেচার নষ্ট হয়ে যাবে।</li></ol>` },
      { h: 'অ্যাক্টিভেশন, নবায়ন ও আপগ্রেড', body: `
        <p><b>অ্যাক্টিভেশন:</b> গ্রাহক <b>Administration → License</b>-এ <code>.slmlic</code> আপলোড বা টেক্সট পেস্ট করে <b>Activate</b> চাপবেন।</p>
        ${img('04-license-active.png', 'অ্যাক্টিভেশনের পর License পাতা (আসল অ্যাপ, টেস্ট লাইসেন্স)।', 'small')}
        <p><b>নবায়ন:</b> একই Installation ID-র জন্য নতুন লাইসেন্স দিন; গ্রাহক একই পাতায় অ্যাক্টিভেট করবেন। রিইনস্টল লাগবে না, ডেটা বদলাবে না।</p>
        <p><b>মেয়াদ শেষ হলে:</b> grace days-এর পর সিস্টেম <b>শুধু-পড়া</b> হয়ে যায়: সব পুরনো রেকর্ড দেখা, প্রিন্ট, রিপোর্ট, এক্সপোর্ট ও ব্যাকআপ চলে; নতুন লেনদেন বন্ধ থাকে। <b>কোনো ডেটা মুছে যায় না।</b></p>
        <p><b>সফটওয়্যার আপগ্রেড:</b> নতুন সেটআপ ফাইল পাঠান; গ্রাহক সার্ভার পিসিতে চালাবেন। ডাটাবেস, ইউজার, সেটিংস, Installation ID ও অ্যাক্টিভেশন থেকে যায়; ডাটাবেস পরিবর্তনের আগে স্বয়ংক্রিয় ব্যাকআপ হয়।</p>
        <p><b>নতুন পিসিতে সরানো:</b> নতুন পিসির Installation ID আলাদা। গ্রাহক ব্যাকআপ রিস্টোর করবেন, আপনি নতুন ID-র জন্য লাইসেন্স দেবেন।</p>
        <p><b>রিভোকেশন:</b> সফটওয়্যার সম্পূর্ণ অফলাইনে চলে; অনলাইন রিভোকেশন নেই। ইন্টারনেট ছাড়া পিসিতে লাইসেন্স মেয়াদ শেষ হওয়া পর্যন্ত চলবে। ঝুঁকি কমাতে মাসিক বা বার্ষিক লাইসেন্স দিন।</p>` },
      { h: 'সাইনিং কী সুরক্ষা', body: `
        <ul><li>SLM ও কী আলাদা, পাসওয়ার্ড-সুরক্ষিত, BitLocker এনক্রিপ্ট করা পিসিতে রাখুন; সেই পিসিতে ইমেইল বা ব্রাউজিং করবেন না।</li>
        <li>SLM কী ও ডাটাবেসের অন্তত দুটি এনক্রিপ্ট করা অফলাইন ব্যাকআপ রাখুন (দুটি আলাদা জায়গায় USB)। কী হারালে পুরনো গ্রাহকদের লাইসেন্স নবায়ন করতে পারবেন না।</li>
        <li>প্রাইভেট কী কখনো শেয়ার্ড ফোল্ডার, চ্যাট, ইমেইল, ক্লাউড, সোর্স রিপোজিটরি বা ইনস্টলারে রাখবেন না।</li>
        <li>কী হারালে বা ফাঁস হলে: SLM-এ নতুন কী তৈরি করুন, <code>installer/vendor-publickey.pem</code> বদলান, ইনস্টলার আবার বিল্ড করুন এবং সব লাইসেন্স নতুন কী দিয়ে ইস্যু করুন।</li></ul>` },
      { h: 'প্রতিটি নতুন গ্রাহকের চেকলিস্ট', body: `<table><tr><th>#</th><th>ধাপ</th><th>সম্পন্ন</th></tr>
        ${['SLM-এ গ্রাহক নিবন্ধিত', 'ইনস্টলার + চেকসাম + গাইড পাঠানো হয়েছে', 'Installation ID পাওয়া গেছে', 'লাইসেন্সের ধরন, লিমিট, মডিউল ও grace days ঠিক হয়েছে', 'Device ID = Installation ID দিয়ে লাইসেন্স তৈরি', '.slmlic পাঠানো; গ্রাহক "Active" নিশ্চিত করেছেন', 'নবায়নের তারিখ ক্যালেন্ডারে লেখা'].map((x, i) => `<tr><td>${i + 1}</td><td>${x}</td><td>☐</td></tr>`).join('')}</table>` },
    ],
  };

  // ================================================================ B. Customer Installation Guide
  const installEn = {
    lang: 'en', file: 'B-Customer-Installation-Guide-EN.pdf', labels: L.en, footer: 'Customer Installation Guide',
    title: 'Customer Installation Guide', subtitle: 'Install, set up your business, activate your license, sign in, connect phones and printers, update', audience: 'For customers and their IT staff',
    sections: [
      { h: 'Before you start', body: `
        <table><tr><th>You need</th><th>Notes</th></tr>
        <tr><td>One Windows 10 or 11 PC (64-bit) as the <b>server</b></td><td>The PC that stays on during business hours. Other PCs, phones and tablets use it through the browser.</td></tr>
        <tr><td>Administrator rights</td><td>Only for installation.</td></tr>
        <tr><td>2 GB free disk space</td><td>Plus space for your data and backups.</td></tr>
        <tr><td>Your license file (<code>.slmlic</code>)</td><td>From your software vendor. You can install first and activate later.</td></tr></table>
        <p>Setup installs everything itself, including its own private database. It does not change other programs or other databases on the PC. You do not need CMD, PowerShell or any database configuration.</p>` },
      { h: 'Install on Windows', body: `
        <ol><li>Double-click <code>SmartBusinessHubWebPro-1.1.0-Setup.exe</code> and click <b>Yes</b> at the Windows administrator prompt.</li>
        <li>Read the notices and keep the suggested program folder.</li>
        <li><b>Network</b> page: keep port <b>5080</b>. Tick <b>Allow phones, tablets and other PCs on this network</b> if other devices will use the system.</li>
        <li>Click <b>Install</b>. Setup copies the program, creates the database and starts two Windows services that start automatically with Windows. This can take a few minutes.</li>
        <li>On the last page, tick <b>Open Smart Business Hub Web Pro in the browser</b> and click <b>Finish</b>.</li></ol>
        <p>Setup creates a desktop shortcut <b>Smart Business Hub Web Pro</b> (opens the app) and <b>Server Manager</b> (start/stop, network settings, QR code for phones).</p>
        <div class="note">A new installation starts with an <b>empty</b> business database: no demo products or sample records are added.</div>` },
      { h: 'First-time business setup', body: `
        <p>The first time you open the app, the setup wizard asks for your company details, business type (for a restaurant or cafeteria choose <b>Cafeteria / restaurant</b>), VAT settings and the <b>owner</b> account.</p>
        ${img('01-setup.png', 'First-time setup wizard (real application).')}
        <p>The business type turns on the matching modules and, for cafeterias, the touch POS. You can change both later in <b>Settings</b>.</p>` },
      { h: 'Activate your license', body: `
        <ol><li>Sign in as the owner and open <b>Administration → License</b>.</li>
        <li>Click <b>Copy</b> next to the <b>Installation ID</b> and send it to your vendor.</li>
        <li>When you receive your <code>.slmlic</code> file, choose the file (or paste its text into the box) and click <b>Activate</b>.</li></ol>
        ${img('03-license-not-activated.png', 'License page before activation (real application, test data).')}
        ${img('04-license-active.png', 'License page after activation (test license).', 'small')}
        <p>Until a license is active, you can look around but cannot record sales or other transactions. <b>Renewing</b>: activate the new file on the same page — no reinstall. If a license expires, all your records remain available to view, print, export and back up.</p>` },
      { h: 'Sign in and set passwords', body: `
        ${img('02-login.png', 'Sign-in page (real application).', 'small')}
        <ul><li>Sign in with the owner user name and password you chose in the setup wizard.</li>
        <li>Create one account per employee in <b>Administration → Users &amp; roles</b> and give each the right role (for example Cashier). Never share the owner account.</li>
        <li>Each user can change their password under <b>My account</b>. Passwords need at least 8 characters; longer is better.</li>
        <li>After several wrong passwords an account is locked for a while; an administrator can unlock it.</li></ul>
        ${img('25-users.png', 'Users and roles (real application).', 'small')}` },
      { h: 'Use phones, tablets and other PCs (LAN and QR code)', body: `
        <ol><li>On the server PC, open <b>Server Manager</b> from the desktop.</li>
        <li>Make sure <b>Allow access from other devices on this network (LAN)</b> is ticked, then click <b>Save and restart server</b>.</li>
        <li>Connect the phone or tablet to the <b>same Wi-Fi</b>. In Server Manager (or in the app under <b>Administration → Server</b>), scan the <b>QR code</b> with the phone camera, or type the address shown, e.g. <code>http://192.168.1.20:5080</code>.</li>
        <li>Sign in with your own user account.</li></ol>
        ${img('23-server.png', 'Administration → Server: addresses and QR code for phones (real application).', 'small')}
        ${img('26-mobile-pos.png', 'The cafeteria POS on a phone (real application).', 'phone')}
        <div class="note">If Windows marks your network as <b>Public</b>, change it to <b>Private</b> (Windows Settings → Network). The database is never opened to the network. For the phone camera scanner, HTTPS is required; see the Mobile &amp; LAN guide in the Start menu (Guides).</div>` },
      { h: 'Printer setup', body: `
        <ol><li>Install your receipt printer (80 mm or 58 mm) or A4 printer in Windows with the manufacturer's driver and print a Windows test page.</li>
        <li>In the app, open <b>Settings → Receipt size</b> on each PC or tablet that prints, and choose 80 mm, 58 mm or A4. The choice is saved per device.</li>
        <li>The first time you print, the browser print window opens: choose your printer, set <b>Margins: None</b>, turn off <b>Headers and footers</b>, and click Print. The browser remembers the printer.</li>
        <li><b>Kitchen tickets</b> (cafeteria) print on the same receipt printer, without prices. To print one automatically after each sale, tick <b>Print a kitchen ticket automatically</b> in <b>Settings → Company</b>.</li></ol>
        ${img('14-settings-pos-mode.png', 'Settings: POS screen (retail or cafeteria) and automatic kitchen tickets (real application).', 'small')}` },
      { h: 'Software updates', body: `
        <ol><li>Get the new setup file from your vendor.</li>
        <li>Optional but recommended: in <b>Administration → Backup &amp; restore</b>, click <b>Back up now</b>.</li>
        <li>Run the new setup on the <b>server PC</b>. It stops the services, updates the program and starts them again. It does not ask for the network settings again.</li>
        <li>Your data, users, settings, license and Installation ID are kept. Before changing the database, the server makes an automatic <b>pre-upgrade backup</b>.</li>
        <li>Other devices only need to reload the page.</li></ol>` },
      { h: 'Troubleshooting', body: `
        <table><tr><th>Problem</th><th>What to do</th></tr>
        <tr><td>Browser cannot open the app</td><td>Open <b>Server Manager</b>; if a service is stopped, click <b>Start</b>. Restart the PC if needed.</td></tr>
        <tr><td>Setup says the Visual C++ runtime is missing</td><td>Install it from Microsoft (link shown in the message) and run setup again. Nothing was changed.</td></tr>
        <tr><td>Phone cannot connect</td><td>Same Wi-Fi? Network set to Private? LAN ticked in Server Manager? Guest Wi-Fi often blocks devices from seeing each other.</td></tr>
        <tr><td>"Device limit reached"</td><td>Remove unused devices in <b>Users → Devices</b>, or ask your vendor for more devices.</td></tr>
        <tr><td>"This license is bound to another installation"</td><td>Send the Installation ID shown on the License page to your vendor and ask for a license for it.</td></tr>
        <tr><td>Setup failed</td><td>Click <b>Yes</b> to open the setup log and send it to your vendor. No data was deleted; running setup again continues safely.</td></tr></table>` },
    ],
  };
  const installAr = {
    lang: 'ar', file: 'B-Customer-Installation-Guide-AR.pdf', labels: L.ar, footer: 'دليل التثبيت للعميل',
    title: 'دليل التثبيت للعميل', subtitle: 'التثبيت، إعداد المنشأة، تفعيل الترخيص، تسجيل الدخول، الجوال والطابعات، التحديثات', audience: 'للعملاء وفنيي تقنية المعلومات',
    sections: [
      { h: 'قبل البدء', body: `
        <table><tr><th>المتطلبات</th><th>ملاحظات</th></tr>
        <tr><td>جهاز ويندوز 10 أو 11 (64 بت) يعمل <b>كخادم</b></td><td>الجهاز الذي يبقى مشغلًا أثناء العمل. الأجهزة الأخرى والجوالات تستخدمه عبر المتصفح.</td></tr>
        <tr><td>صلاحيات المسؤول</td><td>للتثبيت فقط.</td></tr>
        <tr><td>مساحة فارغة 2 جيجابايت</td><td>بالإضافة إلى مساحة للبيانات والنسخ الاحتياطية.</td></tr>
        <tr><td>ملف الترخيص (<code>.slmlic</code>)</td><td>من مورّد البرنامج. يمكنك التثبيت أولًا ثم التفعيل لاحقًا.</td></tr></table>
        <p>يثبّت برنامج الإعداد كل شيء تلقائيًا، بما في ذلك قاعدة بيانات خاصة به، ولا يغيّر البرامج أو قواعد البيانات الأخرى. لا حاجة إلى CMD أو PowerShell أو إعداد قاعدة بيانات.</p>` },
      { h: 'التثبيت على ويندوز', body: `
        <ol><li>انقر نقرًا مزدوجًا على <code>SmartBusinessHubWebPro-1.1.0-Setup.exe</code> ثم اختر <b>نعم</b> في نافذة صلاحيات المسؤول.</li>
        <li>اقرأ الإشعارات واترك مجلد البرنامج المقترح.</li>
        <li>صفحة <b>الشبكة</b>: اترك المنفذ <b>5080</b>. فعّل <b>السماح للجوالات والأجهزة الأخرى على الشبكة</b> إذا كانت أجهزة أخرى ستستخدم النظام.</li>
        <li>اضغط <b>تثبيت</b>. ينسخ البرنامج وينشئ قاعدة البيانات ويشغّل خدمتين تبدآن تلقائيًا مع ويندوز. قد يستغرق ذلك بضع دقائق.</li>
        <li>في الصفحة الأخيرة اختر <b>فتح البرنامج في المتصفح</b> ثم <b>إنهاء</b>.</li></ol>
        <p>يُنشئ الإعداد اختصارين على سطح المكتب: <b>Smart Business Hub Web Pro</b> لفتح البرنامج، و<b>Server Manager</b> للتشغيل والإيقاف وإعدادات الشبكة ورمز QR للجوال.</p>
        <div class="note">يبدأ التثبيت الجديد بقاعدة بيانات <b>فارغة</b>: لا تُضاف منتجات أو سجلات تجريبية.</div>` },
      { h: 'الإعداد الأول للمنشأة', body: `
        <p>عند فتح البرنامج لأول مرة يطلب معالج الإعداد بيانات المنشأة ونوع النشاط (للمطاعم والكافتيريات اختر <b>كافتيريا / مطعم</b>) وإعدادات الضريبة وحساب <b>المالك</b>.</p>
        ${img('01-setup.png', 'معالج الإعداد الأول (التطبيق الفعلي).')}
        <p>نوع النشاط يفعّل الوحدات المناسبة، وفي الكافتيريا يفعّل شاشة البيع باللمس. يمكن تغييرهما لاحقًا من <b>الإعدادات</b>.</p>` },
      { h: 'تفعيل الترخيص', body: `
        <ol><li>سجّل الدخول بحساب المالك وافتح <b>الإدارة ← الترخيص</b>.</li>
        <li>اضغط <b>نسخ</b> بجانب <b>رقم التثبيت</b> وأرسله إلى المورّد.</li>
        <li>عند استلام ملف <code>.slmlic</code> اختر الملف (أو الصق نصه في المربع) واضغط <b>تفعيل</b>.</li></ol>
        ${img('ar-03-license.png', 'صفحة الترخيص (التطبيق الفعلي بالواجهة العربية، بيانات تجريبية).')}
        <p>قبل التفعيل يمكنك التصفح لكن لا يمكن تسجيل المبيعات أو العمليات. <b>التجديد</b>: فعّل الملف الجديد من الصفحة نفسها دون إعادة تثبيت. عند انتهاء الترخيص تبقى جميع السجلات متاحة للعرض والطباعة والتصدير والنسخ الاحتياطي.</p>` },
      { h: 'تسجيل الدخول وكلمات المرور', body: `
        ${img('02-login.png', 'صفحة تسجيل الدخول (يمكن اختيار العربية من الأعلى).', 'small')}
        <ul><li>سجّل الدخول باسم المستخدم وكلمة المرور التي اخترتها في معالج الإعداد.</li>
        <li>أنشئ حسابًا لكل موظف من <b>الإدارة ← المستخدمون والأدوار</b> وامنحه الدور المناسب (مثل كاشير). لا تشارك حساب المالك.</li>
        <li>يمكن لكل مستخدم تغيير كلمة مروره من <b>حسابي</b>. الحد الأدنى 8 أحرف.</li>
        <li>بعد عدة محاولات خاطئة يُقفل الحساب مؤقتًا، ويمكن للمسؤول فتحه.</li></ul>` },
      { h: 'الجوال والأجهزة الأخرى (الشبكة المحلية ورمز QR)', body: `
        <ol><li>على جهاز الخادم افتح <b>Server Manager</b> من سطح المكتب.</li>
        <li>تأكد من تفعيل <b>السماح بالوصول من الأجهزة الأخرى على الشبكة (LAN)</b> ثم اضغط <b>حفظ وإعادة تشغيل الخادم</b>.</li>
        <li>اربط الجوال بنفس شبكة Wi-Fi، ثم امسح <b>رمز QR</b> بكاميرا الجوال من Server Manager أو من <b>الإدارة ← الخادم</b> في البرنامج، أو اكتب العنوان الظاهر مثل <code>http://192.168.1.20:5080</code>.</li>
        <li>سجّل الدخول بحسابك.</li></ol>
        ${img('23-server.png', 'الإدارة ← الخادم: العناوين ورمز QR للجوال (التطبيق الفعلي).', 'small')}
        <div class="note">إذا صنّف ويندوز الشبكة <b>عامة</b> فغيّرها إلى <b>خاصة</b>. قاعدة البيانات لا تُفتح للشبكة أبدًا. لماسح الباركود بالكاميرا يلزم HTTPS؛ راجع دليل الجوال والشبكة في قائمة ابدأ.</div>` },
      { h: 'إعداد الطابعة', body: `
        <ol><li>ثبّت طابعة الإيصالات (80 أو 58 مم) أو طابعة A4 في ويندوز بتعريف الشركة المصنّعة واطبع صفحة اختبار.</li>
        <li>في البرنامج افتح <b>الإعدادات ← حجم الإيصال</b> على كل جهاز يطبع واختر 80 مم أو 58 مم أو A4. يُحفظ الاختيار لكل جهاز.</li>
        <li>عند أول طباعة تظهر نافذة الطباعة في المتصفح: اختر الطابعة، واضبط <b>الهوامش: بلا</b>، وألغِ <b>الرأس والتذييل</b>. يتذكر المتصفح الطابعة.</li>
        <li><b>تذاكر المطبخ</b> (الكافتيريا) تُطبع على طابعة الإيصالات دون أسعار. للطباعة التلقائية بعد كل بيع فعّل <b>طباعة تذكرة المطبخ تلقائيًا</b> من <b>الإعدادات</b>.</li></ol>` },
      { h: 'تحديثات البرنامج', body: `
        <ol><li>احصل على ملف الإعداد الجديد من المورّد.</li>
        <li>يُفضّل أخذ نسخة احتياطية من <b>الإدارة ← النسخ الاحتياطي والاستعادة ← نسخ احتياطي الآن</b>.</li>
        <li>شغّل ملف الإعداد الجديد على <b>جهاز الخادم</b>. يوقف الخدمات ويحدّث البرنامج ثم يشغّلها.</li>
        <li>تبقى البيانات والمستخدمون والإعدادات والترخيص ورقم التثبيت كما هي، ويأخذ الخادم نسخة احتياطية تلقائية قبل أي تعديل على قاعدة البيانات.</li>
        <li>الأجهزة الأخرى تحتاج فقط إلى إعادة تحميل الصفحة.</li></ol>` },
      { h: 'حل المشكلات', body: `
        <table><tr><th>المشكلة</th><th>الحل</th></tr>
        <tr><td>المتصفح لا يفتح البرنامج</td><td>افتح <b>Server Manager</b>؛ إذا كانت خدمة متوقفة اضغط <b>تشغيل</b>، أو أعد تشغيل الجهاز.</td></tr>
        <tr><td>رسالة نقص Visual C++</td><td>ثبّته من موقع مايكروسوفت (الرابط في الرسالة) ثم شغّل الإعداد مرة أخرى. لم يتغير شيء.</td></tr>
        <tr><td>الجوال لا يتصل</td><td>نفس شبكة Wi-Fi؟ الشبكة خاصة؟ LAN مفعّل؟ شبكات الضيوف تمنع الأجهزة غالبًا.</td></tr>
        <tr><td>"تم بلوغ حد الأجهزة"</td><td>احذف الأجهزة غير المستخدمة من <b>المستخدمون ← الأجهزة</b> أو اطلب ترخيصًا بأجهزة أكثر.</td></tr>
        <tr><td>"الترخيص مرتبط بتثبيت آخر"</td><td>أرسل رقم التثبيت الظاهر في صفحة الترخيص إلى المورّد واطلب ترخيصًا له.</td></tr>
        <tr><td>فشل الإعداد</td><td>اختر <b>نعم</b> لفتح سجل الإعداد وأرسله إلى المورّد. لم تُحذف أي بيانات، وإعادة التشغيل آمنة.</td></tr></table>` },
    ],
  };

  // ================================================================ C. Customer Daily User Manual
  const dailyEn = {
    lang: 'en', file: 'C-Customer-Daily-User-Manual-EN.pdf', labels: L.en, footer: 'Customer Daily User Manual',
    title: 'Daily User Manual', subtitle: 'Products, Smart PDF menu import, bulk images, POS, purchases, inventory, customers and suppliers, accounting, reports, backup', audience: 'For owners, managers and cashiers',
    sections: [
      { h: 'Dashboard and navigation', body: `${img('17-dashboard.png', 'Dashboard (real application, test data).')}
        <p>The menu on the left groups the screens: <b>Sales</b>, <b>Stock</b>, <b>Finance</b> and <b>Administration</b>. You only see what your role allows. Switch the language (English, العربية, বাংলা) and the dark mode at the top. The search box finds products, customers and invoices.</p>` },
      { h: 'Product management', newPage: true, body: `${img('15-products.png', 'Products list (real application, test data).')}
        <ol><li><b>Products → New</b>: enter the English and Arabic name, category, unit, prices and VAT rate. Leave the SKU empty to have one generated.</li>
        <li>Add one or more barcodes; the POS scanner finds the product by any of them.</li>
        <li><b>Photo</b>: upload a JPG, PNG or WebP image. It appears on the POS cards.</li>
        <li><b>Sizes &amp; add-ons</b> tab (cafeterias): add sizes (e.g. Small 8, Large 12) and add-ons with extra charges (e.g. Extra cheese +2). Untick <b>Track stock</b> for made-to-order food.</li></ol>
        ${img('16-product-sizes.png', 'Sizes &amp; add-ons of a product (real application, test data).', 'small')}
        <p>The product screen warns about possible duplicates (same name or barcode) while you type. Price changes are kept in the price history.</p>` },
      { h: 'Smart PDF menu import', newPage: true, body: `
        <p>Turns a restaurant or cafeteria menu into products — on this computer, without internet and without paid services.</p>
        <ol><li>Open <b>Bulk import → Smart PDF menu</b>. Choose <b>Import into</b>: Products or Master product library.</li>
        <li>Choose one or more files: PDF (several pages, also scanned menus) or photos of the menu (JPG, PNG, WebP). Click <b>Read menu</b>.</li>
        <li>The app reads the PDF text, or recognises the text (OCR, Arabic and English) on scanned pages and photos, finds the food photographs and matches each photo to the nearest item.</li>
        <li><b>Check every item</b> beside the original page. Click an item to highlight it on the page. Correct names, prices, categories, sizes and descriptions directly in the list.</li>
        <li>Items with problems are marked: <i>name missing</i>, <i>price missing</i>, <i>name each size</i>, <i>unclear reading</i>, <i>check price</i>. They are not selected until you fix them or click <b>I checked it</b>. Open <b>Text read from the page</b> to compare.</li>
        <li><b>Photos</b>: click the photo box of an item to choose another photo found on the page, to <b>Crop from page</b> (drag a rectangle on the page), to upload a file, or to remove the photo.</li>
        <li><b>Duplicates</b>: items that already exist are marked <i>Duplicate</i> and are not imported; existing products are never changed. You can attach the photo to the existing product only after confirming.</li>
        <li>Select items one by one or with <b>Select all</b>, then click <b>Import</b> and confirm.</li></ol>
        ${img('06-pdf-menu-review.png', 'Review of a menu read from a PDF: original page with detected items and photos on the left, editable items on the right (real application, synthetic test menu).')}
        ${img('07-scanned-menu-ocr.png', 'A scanned menu image read with offline OCR; uncertain items are flagged for review (real application, synthetic test menu).')}
        <div class="note">Only what is printed on the menu is used: the app never invents names, prices or photos. OCR on photos and scans is less accurate than PDF text, so review every item before importing.</div>` },
      { h: 'Bulk product image import', newPage: true, body: `
        <ol><li>Open <b>Bulk import → Product images</b>.</li>
        <li>Choose many JPG/PNG/WebP files and/or ZIP files with images.</li>
        <li>Images are matched by file name to SKU, barcode or product name: <code>Food001.jpg</code> matches SKU <code>FOOD001</code>. Optionally choose a <b>mapping sheet</b> (Excel/CSV with <code>image_filename</code> and <code>sku</code>, <code>barcode</code> or <code>name_en</code>); download the <b>Bulk images</b> template for it.</li>
        <li>Click <b>Match images</b>. Check the list: choose the right product when several match, or click <b>Match manually</b> to search.</li>
        <li>Products that already have a photo are not changed unless you tick <b>Replace the current image (approved)</b>.</li>
        <li>Click <b>Attach</b> and confirm. Images are compressed and stored on the server; progress and errors are shown. Click <b>Download report</b> for a CSV report.</li></ol>
        ${img('08-bulk-images.png', 'Bulk image import with automatic matching (real application, test images).')}
        <h3>Spreadsheet import (Excel, CSV, TXT, TSV)</h3>
        <p><b>Bulk import → Excel / CSV / TXT / TSV</b> keeps working as before. Download a template for <b>hardware stores, supermarkets or cafeterias</b>; the first sheet is the one imported, examples are on a separate sheet that is never imported. The optional <code>image_filename</code> column names a photo; choose the image files or ZIP next to the spreadsheet and they are attached to the new products. Cafeteria templates also have <code>sizes</code> (<code>Small/صغير=8|Large/كبير=12</code>), <code>addons</code> and <code>track_stock</code>.</p>
        ${img('05-import-sheet.png', 'Spreadsheet import and template downloads (real application).', 'small')}` },
      { h: 'POS sales — cafeteria touch screen', newPage: true, body: `
        <p>Choose the POS screen in <b>Settings → Company → Point of Sale screen</b>: <b>Retail</b> (barcode, units) or <b>Cafeteria / restaurant</b> (touch, photos). In cafeteria mode the retail screen is still one tap away (<b>Retail view</b>).</p>
        ${img('09-cafeteria-pos.png', 'Cafeteria POS: photo cards with English and Arabic names and prices, category tabs, card size, fullscreen (real application, test data).')}
        <ol><li><b>Tap a product photo</b> to add it to the bill. Items with sizes or add-ons open a choice window first; add a note for the kitchen there.</li>
        <li>Use the category tabs, the search box, the card size buttons (S/M/L) and the fullscreen button. <b>+ New category</b> creates a category (then assign products to it).</li>
        <li>Choose <b>Dine-in</b> or <b>Takeaway</b>, change quantities with + and −, tap a line to change its size or note, and write order notes (table number, customer name).</li>
        <li>Tap <b>Pay</b>, enter cash/card, and complete. Print the receipt (with VAT and QR code) and the <b>kitchen ticket</b>.</li></ol>
        ${img('10-cafeteria-options.png', 'Choosing a size and adding a kitchen note (real application).', 'small')}
        ${img('11-cafeteria-bill.png', 'Bill with dine-in/takeaway, sizes, notes and server-calculated VAT (real application).', 'small')}
        <p>Prices, sizes, add-ons and VAT are always calculated by the server. Use <b>Hold</b> to park an order and <b>Held</b> to resume it.</p>
        <h3>Retail POS</h3>${img('13-retail-pos.png', 'Retail POS with barcode search, units, customers and wholesale prices (real application).', 'small')}` },
      { h: 'Purchases', newPage: true, body: `${img('18-purchases.png', 'Purchases (real application).', 'small')}
        <ol><li><b>Purchases → New</b>: choose the supplier, add products with quantity and cost, and save. Stock and the average cost are updated.</li>
        <li>Record payment now or later in <b>Payments &amp; receipts</b>. Purchase returns reverse stock and the supplier balance.</li></ol>` },
      { h: 'Inventory', body: `${img('19-inventory.png', 'Inventory (real application).', 'small')}
        <ul><li><b>Inventory</b>: stock by warehouse, low-stock list, adjustments (opening stock, damage) and transfers between warehouses.</li>
        <li><b>Stock counts</b>: count shelves (also on a phone) and post the differences.</li>
        <li><b>Labels</b>: print barcode labels.</li>
        <li>Made-to-order food with <b>Track stock</b> off is never counted in stock.</li></ul>` },
      { h: 'Customers and suppliers', body: `${img('20-customers.png', 'Customers (real application).', 'small')}
        <p>Add customers (VAT number for tax invoices, credit limit, special prices) and suppliers. Open a customer to see the statement and balance, print it, and record receipts.</p>` },
      { h: 'Accounting and reports', newPage: true, body: `${img('24-accounts.png', 'Chart of accounts (real application).', 'small')}
        <p>Every sale, purchase, payment and expense posts journal entries automatically. Record expenses, payments and receipts, and do the <b>Daily cash closing</b> at the end of each shift.</p>
        ${img('21-reports.png', 'Reports (real application).', 'small')}
        <p><b>Reports</b>: sales, VAT return, profit, stock valuation, customer and supplier balances, trial balance and more. Print or export to PDF, Excel or CSV.</p>
        <div class="note">The simplified tax invoice includes the QR code fields required for Phase 1 e-invoicing. This software does not claim ZATCA Phase 2 (integration) certification.</div>` },
      { h: 'Backup and restore', body: `${img('22-backup.png', 'Backup and restore (real application).', 'small')}
        <ul><li><b>Back up now</b> creates a full backup on the server PC. Scheduled backups run every day at the set time (Settings).</li>
        <li><b>Copy backups to a USB drive or another computer regularly.</b> A backup kept only on the same PC does not protect against a disk failure or theft.</li>
        <li><b>Restore</b>: choose a backup, click <b>Validate</b>, then type the confirmation text. A safety backup of the current data is taken first.</li>
        <li>The license file is not inside backups; keep your <code>.slmlic</code> file safe.</li></ul>` },
      { h: 'Basic troubleshooting', body: `
        <table><tr><th>Problem</th><th>What to do</th></tr>
        <tr><td>"Business transactions are blocked"</td><td>The license is not active or has expired. Open <b>License</b> and activate a new file.</td></tr>
        <tr><td>"The '…' module is not included in your license"</td><td>Ask your vendor for a license with that module.</td></tr>
        <tr><td>POS card shows no photo</td><td>Add a photo in Products or with Bulk import → Product images.</td></tr>
        <tr><td>Menu import found few items</td><td>Use a PDF with real text if possible, or a sharper photo (straight, well lit). Add missing items with <b>Add item</b>.</td></tr>
        <tr><td>Receipt is cut or too small</td><td>Check <b>Settings → Receipt size</b> and the browser print margins (None).</td></tr>
        <tr><td>A phone stopped connecting</td><td>The server PC's address may have changed; scan the QR code again in Server Manager.</td></tr>
        <tr><td>Wrong price in a finished sale</td><td>Make a sales return (credit note); saved sales are never edited.</td></tr></table>` },
    ],
  };
  const dailyAr = {
    lang: 'ar', file: 'C-Customer-Daily-User-Manual-AR.pdf', labels: L.ar, footer: 'دليل الاستخدام اليومي',
    title: 'دليل الاستخدام اليومي', subtitle: 'المنتجات، استيراد قائمة PDF الذكي، الصور الجماعية، نقطة البيع، المشتريات، المخزون، العملاء والموردون، المحاسبة، التقارير، النسخ الاحتياطي', audience: 'للملاك والمديرين والكاشير',
    sections: [
      { h: 'لوحة التحكم والتنقل', body: `${img('ar-05-dashboard.png', 'لوحة التحكم بالواجهة العربية (التطبيق الفعلي، بيانات تجريبية).')}
        <p>القائمة الجانبية مقسّمة إلى <b>المبيعات</b> و<b>المخزون</b> و<b>المالية</b> و<b>الإدارة</b>، ويظهر لكل مستخدم ما يسمح به دوره فقط. غيّر اللغة (English، العربية، বাংলা) والوضع الليلي من الأعلى. مربع البحث يجد المنتجات والعملاء والفواتير.</p>` },
      { h: 'إدارة المنتجات', newPage: true, body: `${img('ar-04-products.png', 'قائمة المنتجات (التطبيق الفعلي، بيانات تجريبية).')}
        <ol><li><b>المنتجات ← جديد</b>: أدخل الاسم بالعربية والإنجليزية والفئة والوحدة والأسعار ونسبة الضريبة. اترك رمز المنتج فارغًا ليُنشأ تلقائيًا.</li>
        <li>أضف باركود أو أكثر؛ يجد الماسح المنتج بأي منها.</li>
        <li><b>الصورة</b>: ارفع صورة JPG أو PNG أو WebP لتظهر على بطاقات نقطة البيع.</li>
        <li>تبويب <b>الأحجام والإضافات</b> (للكافتيريا): أضف الأحجام (مثل صغير 8، كبير 12) والإضافات برسوم إضافية (مثل جبنة إضافية +2). ألغِ <b>تتبع المخزون</b> للأطعمة المحضرة عند الطلب.</li></ol>
        ${img('16-product-sizes.png', 'أحجام وإضافات منتج (التطبيق الفعلي).', 'small')}
        <p>تنبّه الشاشة إلى المنتجات المكررة المحتملة (نفس الاسم أو الباركود)، ويُحفظ سجل تغييرات الأسعار.</p>` },
      { h: 'استيراد قائمة الطعام PDF الذكي', newPage: true, body: `
        <p>يحوّل قائمة المطعم أو الكافتيريا إلى منتجات على هذا الجهاز، دون إنترنت ودون خدمات مدفوعة.</p>
        <ol><li>افتح <b>الاستيراد الجماعي ← قائمة PDF الذكية</b> واختر <b>الاستيراد إلى</b>: المنتجات أو مكتبة المنتجات الرئيسية.</li>
        <li>اختر ملفًا أو أكثر: PDF (متعدد الصفحات أو ممسوح ضوئيًا) أو صور القائمة (JPG وPNG وWebP)، ثم اضغط <b>قراءة القائمة</b>.</li>
        <li>يقرأ البرنامج نص PDF، أو يتعرّف على النص ضوئيًا (عربي وإنجليزي) في الصفحات الممسوحة والصور، ويجد صور الأطعمة ويربط كل صورة بأقرب صنف.</li>
        <li><b>راجع كل صنف</b> بجانب الصفحة الأصلية، وعدّل الأسماء والأسعار والفئات والأحجام والوصف مباشرة.</li>
        <li>تُعلَّم الأصناف غير الواضحة: <i>الاسم مفقود</i>، <i>السعر مفقود</i>، <i>سمِّ كل حجم</i>، <i>قراءة غير واضحة</i>، <i>تحقق من السعر</i>، ولا تُحدد حتى تصححها أو تضغط <b>تم التحقق</b>.</li>
        <li><b>الصور</b>: اضغط على صورة الصنف لاختيار صورة أخرى من الصفحة، أو <b>القص من الصفحة</b> بسحب مستطيل، أو رفع ملف، أو إزالة الصورة.</li>
        <li><b>التكرار</b>: الأصناف الموجودة تُعلَّم <i>مكرر</i> ولا تُستورد، ولا تتغير المنتجات الموجودة إلا بعد تأكيدك.</li>
        <li>حدد الأصناف أو اضغط <b>تحديد الكل</b>، ثم <b>استيراد</b> وأكّد.</li></ol>
        ${img('ar-02-import.png', 'شاشة الاستيراد الجماعي بالعربية (التطبيق الفعلي).', 'small')}
        ${img('06-pdf-menu-review.png', 'مراجعة قائمة مقروءة من PDF: الصفحة الأصلية مع الأصناف والصور المكتشفة، والأصناف القابلة للتعديل (التطبيق الفعلي، قائمة تجريبية).')}
        <div class="note">يُستخدم فقط ما هو مطبوع في القائمة؛ لا يخترع البرنامج أسماء أو أسعارًا أو صورًا. التعرف الضوئي على الصور أقل دقة من نص PDF، فراجع كل صنف قبل الاستيراد.</div>` },
      { h: 'استيراد صور المنتجات جماعيًا', newPage: true, body: `
        <ol><li>افتح <b>الاستيراد الجماعي ← صور المنتجات</b>.</li>
        <li>اختر عدة صور JPG/PNG/WebP و/أو ملفات ZIP.</li>
        <li>تُطابق الصور باسم الملف مع رمز المنتج أو الباركود أو الاسم: <code>Food001.jpg</code> يطابق <code>FOOD001</code>. يمكن اختيار <b>ملف ربط</b> (Excel/CSV) من قالب <b>صور جماعية</b>.</li>
        <li>اضغط <b>مطابقة الصور</b> وراجع القائمة، واختر المنتج الصحيح عند تعدد النتائج أو اضغط <b>مطابقة يدوية</b>.</li>
        <li>المنتجات التي لديها صورة لا تتغير إلا إذا فعّلت <b>استبدال الصورة الحالية (موافق)</b>.</li>
        <li>اضغط <b>إرفاق</b> وأكّد. تُضغط الصور وتُحفظ على الخادم مع عرض التقدم والأخطاء، ويمكن تنزيل تقرير CSV.</li></ol>
        ${img('08-bulk-images.png', 'استيراد الصور مع المطابقة التلقائية (التطبيق الفعلي، صور تجريبية).')}
        <h3>الاستيراد من Excel وCSV وTXT وTSV</h3>
        <p>يعمل كما كان. نزّل قالب <b>محل العدد أو السوبرماركت أو الكافتيريا</b>؛ تُستورد الورقة الأولى فقط، والأمثلة في ورقة منفصلة لا تُستورد. العمود الاختياري <code>image_filename</code> يحدد صورة المنتج، ويمكن اختيار الصور أو ملف ZIP بجانب الملف لإرفاقها بالمنتجات الجديدة.</p>` },
      { h: 'نقطة البيع — شاشة الكافتيريا باللمس', newPage: true, body: `
        <p>اختر شاشة البيع من <b>الإعدادات ← شاشة نقطة البيع</b>: <b>تجزئة</b> (باركود ووحدات) أو <b>كافتيريا / مطعم</b> (لمس وصور). في وضع الكافتيريا تبقى شاشة التجزئة متاحة بزر <b>عرض التجزئة</b>.</p>
        ${img('ar-01-pos.png', 'شاشة الكافتيريا بالعربية: بطاقات بالصور والأسماء والأسعار وتبويبات الفئات (التطبيق الفعلي، بيانات تجريبية).')}
        <ol><li><b>اضغط على صورة المنتج</b> لإضافته إلى الفاتورة. الأصناف ذات الأحجام أو الإضافات تفتح نافذة اختيار أولًا، ويمكن كتابة ملاحظة للمطبخ.</li>
        <li>استخدم تبويبات الفئات والبحث وأزرار حجم البطاقة (S/M/L) وملء الشاشة. <b>+ فئة جديدة</b> لإنشاء فئة.</li>
        <li>اختر <b>محلي</b> أو <b>سفري</b>، وغيّر الكمية بـ + و−، واضغط على السطر لتغيير الحجم أو الملاحظة، واكتب ملاحظات الطلب (رقم الطاولة).</li>
        <li>اضغط <b>دفع</b> وأدخل النقد/البطاقة ثم أكمل. اطبع الإيصال (مع الضريبة ورمز QR) و<b>تذكرة المطبخ</b>.</li></ol>
        ${img('11-cafeteria-bill.png', 'الفاتورة مع محلي/سفري والأحجام والملاحظات والضريبة المحسوبة من الخادم (التطبيق الفعلي).', 'small')}
        <p>تُحسب الأسعار والأحجام والإضافات والضريبة دائمًا على الخادم. استخدم <b>تعليق</b> لحفظ الطلب مؤقتًا و<b>المعلقة</b> لاستئنافه.</p>` },
      { h: 'المشتريات', newPage: true, body: `
        <ol><li><b>المشتريات ← جديد</b>: اختر المورد وأضف المنتجات بالكمية والتكلفة واحفظ. يتحدث المخزون ومتوسط التكلفة.</li>
        <li>سجّل الدفع الآن أو لاحقًا من <b>المدفوعات والمقبوضات</b>. مرتجع المشتريات يعكس المخزون ورصيد المورد.</li></ol>` },
      { h: 'المخزون', body: `
        <ul><li><b>المخزون</b>: الكميات حسب المستودع، والأصناف المنخفضة، والتسويات (رصيد افتتاحي، تالف) والتحويل بين المستودعات.</li>
        <li><b>الجرد</b>: عدّ الرفوف (حتى من الجوال) وترحيل الفروقات.</li>
        <li><b>الملصقات</b>: طباعة ملصقات الباركود.</li>
        <li>الأطعمة المحضرة عند الطلب مع إيقاف <b>تتبع المخزون</b> لا تُحسب في المخزون.</li></ul>` },
      { h: 'العملاء والموردون', body: `<p>أضف العملاء (الرقم الضريبي للفواتير الضريبية، حد الائتمان، أسعار خاصة) والموردين. افتح العميل لعرض كشف الحساب والرصيد وطباعته وتسجيل المقبوضات.</p>` },
      { h: 'المحاسبة والتقارير', body: `
        <p>كل بيع وشراء ودفع ومصروف يُنشئ قيودًا محاسبية تلقائيًا. سجّل المصروفات والمدفوعات والمقبوضات، وأجرِ <b>إقفال الصندوق اليومي</b> في نهاية كل وردية.</p>
        <p><b>التقارير</b>: المبيعات، إقرار ضريبة القيمة المضافة، الأرباح، تقييم المخزون، أرصدة العملاء والموردين، ميزان المراجعة وغيرها، مع الطباعة والتصدير إلى PDF وExcel وCSV.</p>
        <div class="note">تتضمن الفاتورة الضريبية المبسطة حقول رمز QR المطلوبة للمرحلة الأولى من الفوترة الإلكترونية. لا يدّعي هذا البرنامج اعتماد المرحلة الثانية (الربط) من هيئة الزكاة والضريبة والجمارك.</div>` },
      { h: 'النسخ الاحتياطي والاستعادة', body: `
        <ul><li><b>نسخ احتياطي الآن</b> ينشئ نسخة كاملة على جهاز الخادم، والنسخ المجدول يعمل يوميًا في الوقت المحدد.</li>
        <li><b>انسخ النسخ الاحتياطية بانتظام إلى ذاكرة USB أو جهاز آخر.</b> النسخة على الجهاز نفسه لا تحمي من تلف القرص أو السرقة.</li>
        <li><b>الاستعادة</b>: اختر النسخة واضغط <b>تحقق</b> ثم اكتب نص التأكيد. تُؤخذ نسخة أمان من البيانات الحالية أولًا.</li>
        <li>ملف الترخيص غير موجود داخل النسخ الاحتياطية؛ احتفظ بملف <code>.slmlic</code>.</li></ul>` },
      { h: 'حل المشكلات الأساسية', body: `
        <table><tr><th>المشكلة</th><th>الحل</th></tr>
        <tr><td>"العمليات التجارية محظورة"</td><td>الترخيص غير مفعّل أو منتهي. افتح <b>الترخيص</b> وفعّل ملفًا جديدًا.</td></tr>
        <tr><td>"الوحدة غير مشمولة في الترخيص"</td><td>اطلب من المورّد ترخيصًا يشمل الوحدة.</td></tr>
        <tr><td>بطاقة بدون صورة</td><td>أضف صورة من المنتجات أو من الاستيراد الجماعي ← صور المنتجات.</td></tr>
        <tr><td>قراءة القائمة وجدت أصنافًا قليلة</td><td>استخدم PDF نصيًا إن أمكن أو صورة أوضح، وأضف الناقص بزر <b>إضافة صنف</b>.</td></tr>
        <tr><td>الإيصال مقطوع</td><td>راجع <b>الإعدادات ← حجم الإيصال</b> وهوامش الطباعة (بلا).</td></tr>
        <tr><td>الجوال توقف عن الاتصال</td><td>ربما تغيّر عنوان الخادم؛ امسح رمز QR من جديد.</td></tr>
        <tr><td>سعر خاطئ في فاتورة محفوظة</td><td>أنشئ مرتجع مبيعات (إشعار دائن)؛ الفواتير المحفوظة لا تُعدَّل.</td></tr></table>` },
    ],
  };
  // Arabic installation guide uses the license flow diagram too
  installAr.sections[3].body = flowAr + installAr.sections[3].body;
  return [ownerEn, ownerBn, installEn, installAr, dailyEn, dailyAr];
};
