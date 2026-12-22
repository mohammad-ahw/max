// Quota Guard — Google Apps Script Backend (Google Drive JSON Store)
// این کد را در script.google.com قرار دهید و به صورت Web App (دسترسی: Anyone) منتشر کنید.

var DATA_FILE_NAME = 'quota-guard-team-data.json';
// کلید ادمین: در نسخه دیپلوی‌شده روی Google Apps Script یک کلید قوی اینجا قرار دهید تا فقط ادمین بتواند گزارش تیم (doGet) و اکشن‌های ادمین (doPost) را اجرا کند.
var ADMIN_KEY = '';
var MAX_CONVERSATION_DAYS = 30;
var MAX_CONVERSATIONS = 300;

function getOrCreateDataFile_() {
  var files = DriveApp.getFilesByName(DATA_FILE_NAME);
  var best = null;
  var bestTs = -1;
  while (files.hasNext()) {
    var f = files.next();
    var ts = 0;
    try { ts = f.getLastUpdated().getTime(); } catch (err) { ts = 0; }
    if (!best || ts >= bestTs) {
      best = f;
      bestTs = ts;
    }
  }
  if (best) return best;
  var initial = { users: {}, conversations: {}, alerts: [] };
  return DriveApp.createFile(DATA_FILE_NAME, JSON.stringify(initial), MimeType.PLAIN_TEXT);
}

function readStore_() {
  var file = getOrCreateDataFile_();
  var text = file.getBlob().getDataAsString('UTF-8');
  if (!text || text.trim() === '') {
    return { users: {}, conversations: {}, alerts: [] };
  }
  var data = JSON.parse(text);
  if (!data || typeof data !== 'object') {
    throw new Error('Corrupted store JSON: root is not an object');
  }
  if (!data.users) data.users = {};
  if (!data.conversations) data.conversations = {};
  if (!data.alerts) data.alerts = [];
  return data;
}

function writeStore_(data) {
  var file = getOrCreateDataFile_();
  file.setContent(JSON.stringify(data));
}

function jsonOut_(obj) {
  return ContentService
    .createTextOutput(JSON.stringify(obj))
    .setMimeType(ContentService.MimeType.JSON);
}

function doPost(e) {
  var lock = LockService.getScriptLock();
  lock.waitLock(10000);
  try {
    var body = e && e.postData && e.postData.contents ? e.postData.contents : '{}';
    var payload = JSON.parse(body);
    var store = readStore_();
    var nowIso = new Date().toISOString();

    // Admin actions: remove user, remove user email, or dismiss uninstall warning (wait for reactivation)
    if (payload.type === 'admin_delete_user' || payload.type === 'admin_dismiss_uninstall' || payload.type === 'admin_remove_email') {
      if (ADMIN_KEY && payload.adminKey !== ADMIN_KEY) {
        return jsonOut_({ ok: false, error: 'Unauthorized: invalid admin key' });
      }
      var targetKey = (payload.targetUserKey || '').toString().trim();
      if (!targetKey) {
        return jsonOut_({ ok: false, error: 'Missing targetUserKey' });
      }
      if (payload.type === 'admin_delete_user') {
        delete store.users[targetKey];
        for (var dck in store.conversations) {
          if (store.conversations[dck] && store.conversations[dck].userKey === targetKey) {
            delete store.conversations[dck];
          }
        }
      } else if (payload.type === 'admin_dismiss_uninstall' && store.users[targetKey]) {
        store.users[targetKey].uninstallDismissed = true;
      } else if (payload.type === 'admin_remove_email' && store.users[targetKey]) {
        var remEmail = (payload.email || '').toString().trim().toLowerCase();
        if (remEmail) {
          var reg = Array.isArray(store.users[targetKey].registeredEmails) ? store.users[targetKey].registeredEmails : [];
          store.users[targetKey].registeredEmails = reg.filter(function (x) {
            return (x || '').toString().trim().toLowerCase() !== remEmail;
          });
          var remList = Array.isArray(store.users[targetKey].removedEmails) ? store.users[targetKey].removedEmails : [];
          if (remList.indexOf(remEmail) === -1) remList.push(remEmail);
          store.users[targetKey].removedEmails = remList;
          for (var rck in store.conversations) {
            var rc = store.conversations[rck];
            if (rc && rc.userKey === targetKey && (rc.accountEmail || '').toString().trim().toLowerCase() === remEmail) {
              rc.accountEmail = '';
            }
          }
        }
      }
      writeStore_(store);
      return jsonOut_({ ok: true, action: payload.type, targetUserKey: targetKey });
    }

    var userName = (payload.userName || 'کاربر ناشناس').toString().trim();
    var machineId = (payload.machineId || 'unknown').toString().trim();
    var userKey = userName + '@' + machineId;

    if (!store.users[userKey]) {
      store.users[userKey] = {
        userKey: userKey,
        userName: userName,
        machineId: machineId,
        totalTokens: 0,
        heavyTokens: 0,
        totalSteps: 0,
        alertCount: 0,
        lastModel: '',
        lastSeen: nowIso
      };
    }

    var u = store.users[userKey];
    u.userName = userName;
    u.machineId = machineId;
    u.lastSeen = payload.updatedAt || nowIso;
    if (payload.model) u.lastModel = payload.model;
    if (payload.dailyUsage && typeof payload.dailyUsage === 'object') {
      u.dailyUsage = payload.dailyUsage;
    }
    if (payload.todayHourly && typeof payload.todayHourly === 'object') {
      u.todayHourly = payload.todayHourly;
      u.todayHourlyDate = (payload.todayHourlyDate || '').toString().trim();
    }

    // Handle email added notification from client
    if (payload.type === 'email_added') {
      var addedEmail = (payload.accountEmail || '').toString().trim().toLowerCase();
      if (addedEmail) {
        if (!Array.isArray(u.registeredEmails)) u.registeredEmails = [];
        if (u.registeredEmails.indexOf(addedEmail) === -1) u.registeredEmails.push(addedEmail);
        if (Array.isArray(u.removedEmails)) {
          u.removedEmails = u.removedEmails.filter(function (x) {
            return (x || '').toString().trim().toLowerCase() !== addedEmail;
          });
        }
        store.alerts.unshift({
          timestamp: payload.updatedAt || nowIso,
          userName: userName,
          machineId: machineId,
          accountEmail: addedEmail,
          conversationId: '',
          chatTitle: 'افزودن ایمیل جدید',
          model: '',
          tokens: 0,
          sizeBytes: 0,
          steps: 0,
          severity: 'info',
          tone: 'blue',
          burnReason: 'کاربر ' + userName + ' ایمیل ' + addedEmail + ' را اضافه کرد.',
          promptHint: '',
          suggestion: 'حذف ایمیل فقط از طریق پنل ادمین امکان‌پذیر است.',
          lines: ['کاربر ' + userName + ' (' + machineId + ') ایمیل ' + addedEmail + ' را به لیست گزارش اضافه کرد.']
        });
        if (store.alerts.length > 150) store.alerts = store.alerts.slice(0, 150);
      }
      writeStore_(store);
      return jsonOut_({ ok: true, userKey: userKey, emailAdded: addedEmail });
    }

    // Handle uninstall event from client uninstaller
    if (payload.type === 'uninstall') {
      u.uninstalled = true;
      u.uninstallDismissed = false;
      u.uninstalledAt = payload.updatedAt || nowIso;
      u.alertCount = Number(u.alertCount || 0) + 1;
      store.alerts.unshift({
        timestamp: payload.updatedAt || nowIso,
        userName: userName,
        machineId: machineId,
        accountEmail: payload.accountEmail || '',
        conversationId: '',
        chatTitle: 'حذف نرم‌افزار (Uninstall)',
        model: '',
        tokens: 0,
        sizeBytes: 0,
        steps: 0,
        severity: 'critical',
        tone: 'red',
        burnReason: 'آنیستال شدن نرم‌افزار توسط کاربر',
        promptHint: '',
        suggestion: 'در پنل ادمین تصمیم بگیرید کاربر حذف شود یا منتظر فعال‌سازی مجدد بمانید.',
        lines: ['کاربر ' + userName + ' (' + machineId + ') نرم‌افزار مکث را حذف کرده است.']
      });
      if (store.alerts.length > 150) store.alerts = store.alerts.slice(0, 150);
      writeStore_(store);
      return jsonOut_({ ok: true, userKey: userKey, uninstalled: true });
    }

    // Normal activity means the app is active (clear any previous uninstall status)
    if (u.uninstalled) {
      u.uninstalled = false;
      u.uninstallDismissed = false;
    }

    // Batch snapshot sync (periodic 5-min sync of recent conversations + daily/hourly maps)
    if (payload.type === 'sync_snapshot' && Array.isArray(payload.conversations)) {
      for (var si = 0; si < payload.conversations.length; si++) {
        var sc = payload.conversations[si];
        if (!sc) continue;
        var sConvId = (sc.conversationId || '').toString().trim();
        if (!sConvId) continue;
        var sConvKey = userKey + '::' + sConvId;
        var sPrev = store.conversations[sConvKey] || {
          tokens: 0,
          heavyTokens: 0,
          steps: 0,
          alertCount: 0
        };
        store.conversations[sConvKey] = {
          convKey: sConvKey,
          userKey: userKey,
          userName: userName,
          machineId: machineId,
          accountEmail: sc.accountEmail || sPrev.accountEmail || payload.accountEmail || '',
          client: sc.client || sPrev.client || 'antigravity',
          isIde: Boolean(sc.isIde || sPrev.isIde || false),
          cacheCreateTokens: Math.max(Number(sPrev.cacheCreateTokens || 0), Number(sc.cacheCreateTokens || 0)),
          conversationId: sConvId,
          chatTitle: sc.chatTitle || sPrev.chatTitle || '',
          model: sc.model || sPrev.model || '',
          isHeavy: Boolean(sc.isHeavy),
          tokens: Math.max(Number(sPrev.tokens || 0), Number(sc.tokens || 0)),
          totalBurnTokens: Math.max(Number(sPrev.totalBurnTokens || 0), Number(sc.totalBurnTokens || 0)),
          sizeBytes: Math.max(Number(sPrev.sizeBytes || 0), Number(sc.sizeBytes || 0)),
          steps: Math.max(Number(sPrev.steps || 0), Number(sc.steps || 0)),
          browseCount: Math.max(Number(sPrev.browseCount || 0), Number(sc.browseCount || 0)),
          visionCount: Math.max(Number(sPrev.visionCount || 0), Number(sc.visionCount || 0)),
          cmdCount: Math.max(Number(sPrev.cmdCount || 0), Number(sc.cmdCount || 0)),
          fileReadKB: Math.max(Number(sPrev.fileReadKB || 0), Number(sc.fileReadKB || 0)),
          mcpCount: Math.max(Number(sPrev.mcpCount || 0), Number(sc.mcpCount || 0)),
          subagentCount: Math.max(Number(sPrev.subagentCount || 0), Number(sc.subagentCount || 0)),
          burnReason: sc.burnReason || sPrev.burnReason || '',
          promptHint: sc.promptHint || sPrev.promptHint || '',
          suggestion: sc.suggestion || sPrev.suggestion || '',
          updatedAt: sc.updatedAt || sPrev.updatedAt || nowIso
        };
      }
    }

    var convId = (payload.conversationId || '').toString().trim();
    if (convId) {
      var convKey = userKey + '::' + convId;
      var prev = store.conversations[convKey] || {
        tokens: 0,
        heavyTokens: 0,
        steps: 0,
        alertCount: 0
      };
      var newTokens = Number(payload.tokens || 0);
      var newBurnTokens = Number(payload.totalBurnTokens || 0);
      var newSteps = Number(payload.steps || 0);
      var isHeavy = Boolean(payload.isHeavy);

      store.conversations[convKey] = {
        convKey: convKey,
        userKey: userKey,
        userName: userName,
        machineId: machineId,
        accountEmail: payload.accountEmail || prev.accountEmail || '',
        client: payload.client || prev.client || 'antigravity',
        isIde: Boolean(payload.isIde || prev.isIde || false),
        cacheCreateTokens: Number(payload.cacheCreateTokens || prev.cacheCreateTokens || 0),
        conversationId: convId,
        chatTitle: payload.chatTitle || prev.chatTitle || '',
        model: payload.model || prev.model || '',
        isHeavy: isHeavy,
        tokens: Math.max(prev.tokens || 0, newTokens),
        totalBurnTokens: Math.max(prev.totalBurnTokens || 0, newBurnTokens),
        sizeBytes: Number(payload.sizeBytes || prev.sizeBytes || 0),
        steps: Math.max(prev.steps || 0, newSteps),
        browseCount: Number(payload.browseCount || prev.browseCount || 0),
        visionCount: Number(payload.visionCount || prev.visionCount || 0),
        cmdCount: Number(payload.cmdCount || prev.cmdCount || 0),
        fileReadKB: Number(payload.fileReadKB || prev.fileReadKB || 0),
        mcpCount: Number(payload.mcpCount || prev.mcpCount || 0),
        subagentCount: Number(payload.subagentCount || prev.subagentCount || 0),
        burnReason: payload.burnReason || prev.burnReason || '',
        promptHint: payload.promptHint || prev.promptHint || '',
        suggestion: payload.suggestion || prev.suggestion || '',
        updatedAt: payload.updatedAt || nowIso
      };
    }

    // پاکسازی خودکار مکالمات قدیمی‌تر از ۳۰ روز و محدود کردن سقف رکوردها قبل از محاسبه جمع‌ها
    var cutoffMs = Date.now() - (MAX_CONVERSATION_DAYS * 24 * 60 * 60 * 1000);
    var convKeys = Object.keys(store.conversations);
    if (convKeys.length > 0) {
      var kept = [];
      for (var j = 0; j < convKeys.length; j++) {
        var item = store.conversations[convKeys[j]];
        var ts = item && item.updatedAt ? Date.parse(item.updatedAt) : 0;
        if (!ts || ts >= cutoffMs) {
          kept.push({ k: convKeys[j], ts: ts || 0 });
        } else {
          delete store.conversations[convKeys[j]];
        }
      }
      if (kept.length > MAX_CONVERSATIONS) {
        kept.sort(function (a, b) { return b.ts - a.ts; });
        for (var m = MAX_CONVERSATIONS; m < kept.length; m++) {
          delete store.conversations[kept[m].k];
        }
      }
    }

    // Recompute user totals from their remaining conversations
    var sumTokens = 0;
    var sumHeavyTokens = 0;
    var sumSteps = 0;
    var sumCmd = 0;
    var sumMcp = 0;
    var sumSub = 0;
    var sumFileKB = 0;
    var convCount = 0;
    for (var ck in store.conversations) {
      var c = store.conversations[ck];
      if (c.userKey === userKey) {
        convCount++;
        var effTok = Number(c.totalBurnTokens || 0) > 0 ? Number(c.totalBurnTokens) : Number(c.tokens || 0);
        sumTokens += effTok;
        if (c.isHeavy) sumHeavyTokens += effTok;
        sumSteps += Number(c.steps || 0);
        sumCmd += Number(c.cmdCount || 0);
        sumMcp += Number(c.mcpCount || 0);
        sumSub += Number(c.subagentCount || 0);
        sumFileKB += Number(c.fileReadKB || 0);
      }
    }
    u.totalTokens = sumTokens;
    u.heavyTokens = sumHeavyTokens;
    u.totalSteps = sumSteps;
    u.cmdCount = sumCmd;
    u.mcpCount = sumMcp;
    u.subagentCount = sumSub;
    u.fileReadKB = sumFileKB;
    u.conversationCount = convCount;

    if (payload.type === 'alert' && payload.lines && payload.lines.length > 0) {
      u.alertCount = Number(u.alertCount || 0) + 1;
      store.alerts.unshift({
        timestamp: payload.updatedAt || nowIso,
        userName: userName,
        machineId: machineId,
        accountEmail: payload.accountEmail || '',
        conversationId: convId,
        chatTitle: payload.chatTitle || '',
        model: payload.model || '',
        tokens: Number(payload.tokens || 0),
        sizeBytes: Number(payload.sizeBytes || 0),
        steps: Number(payload.steps || 0),
        severity: payload.severity || 'warning',
        tone: payload.tone || 'amber',
        burnReason: payload.burnReason || '',
        promptHint: payload.promptHint || '',
        suggestion: payload.suggestion || '',
        lines: payload.lines
      });
      if (store.alerts.length > 150) {
        store.alerts = store.alerts.slice(0, 150);
      }
    }

    writeStore_(store);
    return jsonOut_({
      ok: true,
      userKey: userKey,
      updatedAt: nowIso,
      removedEmails: Array.isArray(u.removedEmails) ? u.removedEmails : []
    });
  } catch (err) {
    return jsonOut_({ ok: false, error: err.toString() });
  } finally {
    lock.releaseLock();
  }
}

function doGet(e) {
  if (ADMIN_KEY && (!e || !e.parameter || e.parameter.key !== ADMIN_KEY)) {
    return jsonOut_({ ok: false, error: 'Unauthorized: invalid admin key' });
  }
  var store = readStore_();
  var usersList = [];
  var grandTotalTokens = 0;
  var grandHeavyTokens = 0;
  var grandAlerts = 0;

  for (var uk in store.users) {
    var u = store.users[uk];
    grandTotalTokens += Number(u.totalTokens || 0);
    grandHeavyTokens += Number(u.heavyTokens || 0);
    grandAlerts += Number(u.alertCount || 0);
    usersList.push(u);
  }

  for (var i = 0; i < usersList.length; i++) {
    var tok = Number(usersList[i].totalTokens || 0);
    usersList[i].sharePercent = grandTotalTokens > 0
      ? Math.round((tok / grandTotalTokens) * 1000) / 10
      : 0;
  }

  usersList.sort(function (a, b) {
    return Number(b.totalTokens || 0) - Number(a.totalTokens || 0);
  });

  var convList = [];
  for (var ck in store.conversations) {
    convList.push(store.conversations[ck]);
  }
  convList.sort(function (a, b) {
    return (b.updatedAt || '').localeCompare(a.updatedAt || '');
  });

  return jsonOut_({
    ok: true,
    generatedAt: new Date().toISOString(),
    grandTotalTokens: grandTotalTokens,
    grandHeavyTokens: grandHeavyTokens,
    grandAlerts: grandAlerts,
    users: usersList,
    conversations: convList.slice(0, 80),
    alerts: (store.alerts || []).slice(0, 50)
  });
}
