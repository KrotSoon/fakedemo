const inboxProperty = 'REPORT_FOLDER_ID';
const dailyUsageProperty = 'REPORT_DAILY_USAGE';
const dailyReportLimit = 20;
const maxReportBytes = 8192;

// Run once from the Apps Script editor as the account that will receive the reports.
function setupReportInbox() {
  const properties = PropertiesService.getScriptProperties();
  const folderId = properties.getProperty(inboxProperty);
  if (folderId) {
    console.log('https://drive.google.com/drive/folders/' + folderId);
    return;
  }
  const folder = Drive.Files.create({
    name: 'FakeDemo — отчёты',
    mimeType: 'application/vnd.google-apps.folder'
  });
  properties.setProperty(inboxProperty, folder.id);
  console.log('https://drive.google.com/drive/folders/' + folder.id);
}

function doPost(e) {
  const post = e && e.postData;
  if (!post || post.length > maxReportBytes || !/^text\/plain(?:\s*;|$)/i.test(post.type)) {
    return reportResponse({ ok: false, error: 'invalid' });
  }
  const report = post.contents;
  if (!report || report.length > maxReportBytes || !report.startsWith('FakeDemo report 1\n') ||
      /[^\x20-\x7E\n]/.test(report)) {
    return reportResponse({ ok: false, error: 'invalid' });
  }

  const properties = PropertiesService.getScriptProperties();
  const folderId = properties.getProperty(inboxProperty);
  if (!folderId) return reportResponse({ ok: false, error: 'unavailable' });

  const digest = Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256, report, Utilities.Charset.UTF_8);
  const id = digest.map(byte => (byte & 255).toString(16).padStart(2, '0')).join('').slice(0, 20);
  const name = 'FakeDemo-' + id + '.txt';
  const today = new Date().toISOString().slice(0, 10);

  const lock = LockService.getScriptLock();
  if (!lock.tryLock(2500)) return reportResponse({ ok: false, error: 'busy' });
  try {
    const existing = Drive.Files.list({
      q: "'" + folderId + "' in parents and name = '" + name + "' and trashed = false",
      fields: 'files(id)',
      pageSize: 1
    });
    if (existing.files && existing.files.length) return reportResponse({ ok: true, id });

    const usage = JSON.parse(properties.getProperty(dailyUsageProperty) || '{}');
    const count = usage.date === today ? usage.count : 0;
    if (count >= dailyReportLimit) return reportResponse({ ok: false, error: 'limit' });
    const blob = Utilities.newBlob(report, 'text/plain', name);
    // Reserve a slot before saving so a retry after a partial failure cannot exceed the limit.
    properties.setProperty(dailyUsageProperty, JSON.stringify({ date: today, count: count + 1 }));
    Drive.Files.create({ name, parents: [folderId], mimeType: 'text/plain' }, blob);
    return reportResponse({ ok: true, id });
  } catch (error) {
    console.error(error.message);
    return reportResponse({ ok: false, error: 'unavailable' });
  } finally {
    lock.releaseLock();
  }
}

function reportResponse(result) {
  return ContentService.createTextOutput(JSON.stringify(result)).setMimeType(ContentService.MimeType.JSON);
}
