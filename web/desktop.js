(function () {
  "use strict";

  var ws = null;
  var statusData = null;
  var selectedIp = "";
  var mirrorFlip = false;
  var mirrorRot = 0;
  var lastMirrorBlob = null;
  var clipHistory = [];

  var els = {
    machineInfo: document.getElementById("machineInfo"),
    wsStatusDot: document.getElementById("wsStatusDot"),
    wsStatusText: document.getElementById("wsStatusText"),
    metricFps: document.getElementById("metricFps"),
    metricBw: document.getElementById("metricBw"),
    metricClients: document.getElementById("metricClients"),
    btnToggleHttps: document.getElementById("btnToggleHttps"),
    btnPinDesktop: document.getElementById("btnPinDesktop"),
    btnPauseStream: document.getElementById("btnPauseStream"),
    pinBadge: document.getElementById("pinBadge"),
    qrContainer: document.getElementById("qrContainer"),
    ipSelect: document.getElementById("ipSelect"),
    mobileUrlInput: document.getElementById("mobileUrlInput"),
    btnCopyUrl: document.getElementById("btnCopyUrl"),
    btnRotatePin: document.getElementById("btnRotatePin"),
    chkPinRequired: document.getElementById("chkPinRequired"),
    monitorSelect: document.getElementById("monitorSelect"),
    qualityRange: document.getElementById("qualityRange"),
    qualityVal: document.getElementById("qualityVal"),
    maxWidthSelect: document.getElementById("maxWidthSelect"),
    fpsSelect: document.getElementById("fpsSelect"),
    clientsList: document.getElementById("clientsList"),
    phoneMirrorCanvas: document.getElementById("phoneMirrorCanvas"),
    mirrorEmptyOverlay: document.getElementById("mirrorEmptyOverlay"),
    phoneMirrorDot: document.getElementById("phoneMirrorDot"),
    phoneMirrorLabel: document.getElementById("phoneMirrorLabel"),
    btnMirrorFlip: document.getElementById("btnMirrorFlip"),
    btnMirrorRotate: document.getElementById("btnMirrorRotate"),
    btnCopyObsStream: document.getElementById("btnCopyObsStream"),
    btnMirrorSnapshot: document.getElementById("btnMirrorSnapshot"),
    btnMirrorFullscreen: document.getElementById("btnMirrorFullscreen"),
    mirrorViewport: document.getElementById("mirrorViewport"),
    receivedList: document.getElementById("receivedList"),
    sharedList: document.getElementById("sharedList"),
    sharedDropzone: document.getElementById("sharedDropzone"),
    sharedFileInput: document.getElementById("sharedFileInput"),
    btnOpenReceived: document.getElementById("btnOpenReceived"),
    btnOpenShared: document.getElementById("btnOpenShared"),
    clipTextarea: document.getElementById("clipTextarea"),
    clipHistory: document.getElementById("clipHistory"),
    btnPushClip: document.getElementById("btnPushClip"),
    btnCopyClipLocal: document.getElementById("btnCopyClipLocal"),
    adbAvailText: document.getElementById("adbAvailText"),
    scrcpyAvailText: document.getElementById("scrcpyAvailText"),
    adbDevicesList: document.getElementById("adbDevicesList"),
    btnRefreshAdb: document.getElementById("btnRefreshAdb"),
    adbWifiIp: document.getElementById("adbWifiIp"),
    btnAdbConnect: document.getElementById("btnAdbConnect"),
    chkScrcpyOff: document.getElementById("chkScrcpyOff"),
    stageAdbDeviceSelect: document.getElementById("stageAdbDeviceSelect"),
    btnStageLaunchScrcpy: document.getElementById("btnStageLaunchScrcpy"),
    btnStageWebStream: document.getElementById("btnStageWebStream"),
    btnStageDisconnectAdb: document.getElementById("btnStageDisconnectAdb"),
    btnToggleWirelessPanel: document.getElementById("btnToggleWirelessPanel"),
    btnStageInstallAdb: document.getElementById("btnStageInstallAdb"),
    btnTabInstallAdb: document.getElementById("btnTabInstallAdb"),
    adbInstallProgressText: document.getElementById("adbInstallProgressText"),
    deskRipple: document.getElementById("deskRipple"),
    adbTextInput: document.getElementById("adbTextInput"),
    btnAdbSendText: document.getElementById("btnAdbSendText"),
    btnAdbOpenUrl: document.getElementById("btnAdbOpenUrl"),
    btnAdbSwipeUp: document.getElementById("btnAdbSwipeUp"),
    btnAdbSwipeDown: document.getElementById("btnAdbSwipeDown"),
    wirelessAdbCard: document.getElementById("wirelessAdbCard"),
    usbDiagWarn: document.getElementById("usbDiagWarn"),
    mdnsDetectedList: document.getElementById("mdnsDetectedList"),
    stagePairHost: document.getElementById("stagePairHost"),
    stagePairCode: document.getElementById("stagePairCode"),
    btnStagePair: document.getElementById("btnStagePair"),
    stageConnectHost: document.getElementById("stageConnectHost"),
    btnStageConnect: document.getElementById("btnStageConnect"),
    btnStageRefreshAdb: document.getElementById("btnStageRefreshAdb"),
    adbFeedbackBanner: document.getElementById("adbFeedbackBanner"),
    batteryMetricPill: document.getElementById("batteryMetricPill"),
    metricBattery: document.getElementById("metricBattery"),
    activeWindowBadge: document.getElementById("activeWindowBadge"),
    deckPreviewGrid: document.getElementById("deckPreviewGrid"),
    btnDeckReset: document.getElementById("btnDeckReset"),
    deckNewIcon: document.getElementById("deckNewIcon"),
    deckNewLabel: document.getElementById("deckNewLabel"),
    deckNewType: document.getElementById("deckNewType"),
    deckNewValue: document.getElementById("deckNewValue"),
    deckNewAccent: document.getElementById("deckNewAccent"),
    btnDeckAdd: document.getElementById("btnDeckAdd"),
    notifBatteryBadge: document.getElementById("notifBatteryBadge"),
    notifsList: document.getElementById("notifsList"),
    btnNotifOpenPhone: document.getElementById("btnNotifOpenPhone"),
    chkKeepAwake: document.getElementById("chkKeepAwake"),
    chkProximityLock: document.getElementById("chkProximityLock"),
    btnEdgeSwitch: document.getElementById("btnEdgeSwitch"),
    edgeSideSelect: document.getElementById("edgeSideSelect"),
    edgeVirtualCursor: document.getElementById("edgeVirtualCursor"),
    btnOcrLaptop: document.getElementById("btnOcrLaptop"),
    btnOcrPhone: document.getElementById("btnOcrPhone"),
    ocrResultText: document.getElementById("ocrResultText"),
    btnOcrCopy: document.getElementById("btnOcrCopy"),
    aiModelSelect: document.getElementById("aiModelSelect"),
    btnAiRefresh: document.getElementById("btnAiRefresh"),
    aiPromptInput: document.getElementById("aiPromptInput"),
    btnAiAsk: document.getElementById("btnAiAsk"),
    aiAnswerText: document.getElementById("aiAnswerText"),
    tunnelStatusLabel: document.getElementById("tunnelStatusLabel"),
    btnTunnelToggle: document.getElementById("btnTunnelToggle"),
    btnPanicReset: document.getElementById("btnPanicReset"),
    powerTimerPill: document.getElementById("powerTimerPill"),
    metricPowerTimer: document.getElementById("metricPowerTimer"),
    btnCancelPowerTimer: document.getElementById("btnCancelPowerTimer"),
    auditLogList: document.getElementById("auditLogList"),
    toastContainer: document.getElementById("toastContainer")
  };

  var adbStatusCache = null;
  var forceShowWireless = false;
  var deckButtons = [];
  var selectedDeckProfile = "Default";
  var qrMode = "control"; // control | view | tunnel

  function toast(msg) {
    var d = document.createElement("div");
    d.className = "toast";
    d.textContent = msg;
    els.toastContainer.appendChild(d);
    setTimeout(function () { d.remove(); }, 3200);
  }

  function formatBytes(n) {
    if (n < 1024) return n + " B";
    if (n < 1048576) return (n / 1024).toFixed(1) + " KB";
    return (n / 1048576).toFixed(2) + " MB";
  }

  function connectWs() {
    var proto = location.protocol === "https:" ? "wss://" : "ws://";
    ws = new WebSocket(proto + location.host + "/ws?role=desktop&device=LaptopStudio");
    ws.binaryType = "arraybuffer";

    ws.onopen = function () {
      els.wsStatusDot.classList.remove("off");
      els.wsStatusText.textContent = "Studio Live";
    };

    ws.onclose = function () {
      els.wsStatusDot.classList.add("off");
      els.wsStatusText.textContent = "Đang kết nối lại...";
      setTimeout(connectWs, 1500);
    };

    ws.onmessage = function (ev) {
      if (typeof ev.data === "string") {
        var msg = JSON.parse(ev.data);
        if (msg.type === "welcome") {
          applyStatus(msg.status);
          if (typeof msg.clipboard === "string") updateClipboardView(msg.clipboard, false);
          if (msg.deckButtons) { deckButtons = msg.deckButtons; renderDeckStudio(); }
          if (msg.activeWindow) updateActiveWindow(msg.activeWindow);
          if (msg.androidBattery || msg.androidNotifications) renderAndroidSync(msg.androidBattery, msg.androidNotifications, []);
          if (msg.audit) renderAuditLog(msg.audit);
        } else if (msg.type === "status") {
          applyStatus(msg.status);
        } else if (msg.type === "telemetry") {
          els.metricFps.textContent = msg.fps || 0;
          els.metricBw.textContent = Math.round((msg.bytesPerSec || 0) / 1024) + " KB/s";
        } else if (msg.type === "clipboard_update") {
          updateClipboardView(msg.text || "", true);
        } else if (msg.type === "files_updated") {
          refreshFiles();
          if (msg.saved) toast("Đã nhận file: " + msg.saved);
        } else if (msg.type === "deck_updated") {
          deckButtons = msg.buttons || [];
          renderDeckStudio();
        } else if (msg.type === "active_app") {
          updateActiveWindow(msg.window);
        } else if (msg.type === "android_sync") {
          renderAndroidSync(msg.battery, msg.notifications, msg.fresh);
        } else if (msg.type === "tunnel_status") {
          if (statusData) statusData.tunnel = msg;
          renderTunnelStatus(msg);
          updateQrAndUrl();
        } else if (msg.type === "power_timer") {
          renderPowerTimer(msg);
        } else if (msg.type === "audit_updated") {
          renderAuditLog(msg.entries || []);
        } else if (msg.type === "edge_state") {
          renderEdgeState(msg);
        } else if (msg.type === "proximity_warning") {
          toast("🔐 Không thấy điện thoại — PC sẽ tự khóa sau " + (msg.seconds || 15) + " giây!");
        } else if (msg.type === "adb_install") {
          els.adbInstallProgressText.textContent = msg.message || "";
          if (msg.status) renderAdbStatus(msg.status);
          if (!msg.installing && msg.progress === 100) toast("Đã cài xong ADB + scrcpy!");
        } else if (msg.type === "phone_mirror_meta") {
          if (!msg.active) {
            clearPhoneMirrorCanvas("Luồng điện thoại đã dừng");
          } else {
            els.mirrorEmptyOverlay.style.display = "none";
            els.phoneMirrorDot.classList.remove("off");
            els.phoneMirrorLabel.textContent = "Đang nhận " + (msg.source || "Mirror") + " từ điện thoại";
          }
        }
        return;
      }

      var buf = new Uint8Array(ev.data);
      if (buf.length > 9 && buf[0] === 0x02) {
        renderPhoneMirrorFrame(buf.subarray(9));
      }
    };
  }

  function clearPhoneMirrorCanvas(labelText) {
    var c = els.phoneMirrorCanvas;
    if (c && c.width > 0 && c.height > 0) {
      c.getContext("2d").clearRect(0, 0, c.width, c.height);
    }
    lastMirrorBlob = null;
    els.mirrorEmptyOverlay.style.display = "flex";
    els.phoneMirrorDot.classList.add("off");
    els.phoneMirrorLabel.textContent = labelText || "Đang chờ luồng hình từ điện thoại...";
  }

  function renderPhoneMirrorFrame(jpegBytes) {
    lastMirrorBlob = new Blob([jpegBytes], { type: "image/jpeg" });
    var url = URL.createObjectURL(lastMirrorBlob);
    var img = new Image();
    img.onload = function () {
      var c = els.phoneMirrorCanvas;
      if (c.width !== img.width || c.height !== img.height) {
        c.width = img.width;
        c.height = img.height;
      }
      var ctx = c.getContext("2d");
      ctx.drawImage(img, 0, 0);
      URL.revokeObjectURL(url);
      els.mirrorEmptyOverlay.style.display = "none";
      els.phoneMirrorDot.classList.remove("off");
      els.phoneMirrorLabel.textContent = "Live " + img.width + "×" + img.height;
    };
    img.src = url;
  }

  function applyStatus(s) {
    if (!s) return;
    statusData = s;
    els.machineInfo.textContent = s.machineName + " • HTTP :" + s.httpPort + (s.httpsRunning ? " • HTTPS :" + s.httpsPort : "");
    els.pinBadge.textContent = s.pinRequired ? ("PIN: " + (s.pin || "----")) : "PIN: TẮT";
    els.chkPinRequired.checked = !!s.pinRequired;
    els.chkKeepAwake.checked = !!s.keepAwake;
    els.chkProximityLock.checked = !!s.proximityLock;
    if (s.edgeSwitch) {
      els.btnEdgeSwitch.textContent = s.edgeSwitch.enabled ? "🖱️ Xuyên mép: BẬT" : "🖱️ Xuyên mép: Tắt";
      els.btnEdgeSwitch.classList.toggle("btn-accent", !!s.edgeSwitch.enabled);
      els.edgeSideSelect.value = s.edgeSwitch.edge || "right";
    }
    if (s.tunnel) renderTunnelStatus(s.tunnel);
    if (s.powerTimer) renderPowerTimer(s.powerTimer);

    if (s.httpsRunning) {
      els.btnToggleHttps.textContent = "🔒 HTTPS Đang Bật (:" + s.httpsPort + ")";
    }

    var stream = s.stream || {};
    els.qualityRange.value = stream.quality || 62;
    els.qualityVal.textContent = (stream.quality || 62) + "%";
    els.maxWidthSelect.value = String(stream.maxWidth || 1280);
    els.fpsSelect.value = String(stream.targetFps || 24);
    els.btnPauseStream.textContent = stream.paused ? "▶ Tiếp tục Stream" : "⏸ Tạm dừng Stream";
    els.metricFps.textContent = stream.actualFps || 0;
    els.metricBw.textContent = Math.round((stream.bytesPerSec || 0) / 1024) + " KB/s";

    // Network options
    var addrs = s.addresses || [];
    if (els.ipSelect.options.length !== addrs.length) {
      els.ipSelect.innerHTML = "";
      addrs.forEach(function (a) {
        var opt = document.createElement("option");
        opt.value = a.Ip;
        opt.textContent = "[" + a.Kind + "] " + a.Ip + " (" + a.Name + ")";
        els.ipSelect.appendChild(opt);
      });
    }
    if (!selectedIp && addrs.length > 0) selectedIp = addrs[0].Ip;
    if (selectedIp) els.ipSelect.value = selectedIp;
    updateQrAndUrl();

    // Monitors
    var mons = s.monitors || [];
    if (els.monitorSelect.options.length !== mons.length) {
      els.monitorSelect.innerHTML = "";
      mons.forEach(function (m) {
        var opt = document.createElement("option");
        opt.value = String(m.Index);
        opt.textContent = (m.IsPrimary ? "★ " : "") + m.Name + " (" + m.Width + "×" + m.Height + ")";
        els.monitorSelect.appendChild(opt);
      });
    }
    els.monitorSelect.value = String(stream.monitorIndex || 0);

    // Clients
    var mobiles = (s.clients || []).filter(function (c) { return c.role === "mobile"; });
    els.metricClients.textContent = String(mobiles.length);
    if (mobiles.length > 0 && mobiles[0].remoteIp) {
      var cleanPhoneIp = mobiles[0].remoteIp.replace("::ffff:", "");
      if (!els.stagePairHost.value) els.stagePairHost.placeholder = cleanPhoneIp + ":Cổng_ghép_đôi";
      if (!els.stageConnectHost.value) els.stageConnectHost.placeholder = cleanPhoneIp + ":Cổng_kết_nối";
    }
    if (mobiles.length === 0) {
      els.clientsList.innerHTML = '<div class="empty-hint">Chưa có điện thoại kết nối. Quét QR ở trên để bắt đầu!</div>';
    } else {
      els.clientsList.innerHTML = "";
      mobiles.forEach(function (c) {
        var row = document.createElement("div");
        row.className = "client-item";
        row.innerHTML = "<div><strong>📱 " + escapeHtml(c.deviceName) + "</strong><div class='file-sub'>" + escapeHtml(c.remoteIp) + "</div></div>" +
          "<div class='row-gap'><span class='mono'>" + (c.framesSent || 0) + "f</span>" +
          "<button class='btn btn-sm btn-ghost' data-kick='" + escapeHtml(c.id) + "' title='Ngắt kết nối thiết bị này'>✕</button></div>";
        row.querySelector("[data-kick]").onclick = function () {
          fetch("/api/clients/disconnect", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ id: c.id })
          }).then(function () { toast("Đã ngắt kết nối " + c.deviceName); });
        };
        els.clientsList.appendChild(row);
      });
    }
  }

  function updateQrAndUrl() {
    if (!statusData) return;
    var url = "";
    if (qrMode === "tunnel") {
      var pub = statusData.tunnel && statusData.tunnel.publicUrl;
      if (pub) {
        url = pub + "/mobile" + (statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "");
        els.pinBadge.textContent = "PIN Từ xa: " + (statusData.pin || "----");
      } else {
        els.mobileUrlInput.value = "Hãy bấm 'Bật Tunnel 4G' ở dưới để lấy link từ xa";
        els.qrContainer.innerHTML = "<div class='empty-hint' style='padding:20px; color:#070B14;'>Chưa bật Cloudflare Tunnel</div>";
        return;
      }
    } else if (qrMode === "view") {
      var ipV = els.ipSelect.value || "127.0.0.1";
      var schemeV = statusData.httpsRunning ? "https" : "http";
      var portV = statusData.httpsRunning ? statusData.httpsPort : statusData.httpPort;
      url = schemeV + "://" + ipV + ":" + portV + "/mobile?mode=view&pin=" + encodeURIComponent(statusData.viewerPin || "");
      els.pinBadge.textContent = "PIN Xem: " + (statusData.viewerPin || "----");
    } else {
      var ip = els.ipSelect.value || "127.0.0.1";
      var useHttps = statusData.httpsRunning;
      var scheme = useHttps ? "https" : "http";
      var port = useHttps ? statusData.httpsPort : statusData.httpPort;
      var pinPart = statusData.pinRequired && statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "";
      url = scheme + "://" + ip + ":" + port + "/mobile" + pinPart;
      els.pinBadge.textContent = statusData.pinRequired ? ("PIN: " + (statusData.pin || "----")) : "PIN: TẮT";
    }
    els.mobileUrlInput.value = url;
    els.qrContainer.innerHTML = window.NexQR.renderSvg(url, 180);
  }

  function postSettings(patch) {
    fetch("/api/settings", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(patch)
    }).then(function (r) { return r.json(); }).then(applyStatus);
  }

  function refreshFiles() {
    fetch("/api/files").then(function (r) { return r.json(); }).then(function (data) {
      renderFileList(els.receivedList, data.received || [], "received");
      renderFileList(els.sharedList, data.shared || [], "shared");
    });
  }

  function renderFileList(container, items, bucket) {
    if (!items.length) {
      container.innerHTML = '<div class="empty-hint">Chưa có file nào.</div>';
      return;
    }
    container.innerHTML = "";
    items.forEach(function (f) {
      var row = document.createElement("div");
      row.className = "file-row";
      row.innerHTML =
        "<div class='file-meta'><div class='file-name'>" + escapeHtml(f.Name) + "</div>" +
        "<div class='file-sub'>" + formatBytes(f.SizeBytes) + "</div></div>" +
        "<div class='row-gap'>" +
        "<a class='btn btn-sm btn-ghost' href='/api/files/download?bucket=" + bucket + "&name=" + encodeURIComponent(f.Name) + "'>Tải</a>" +
        "<button class='btn btn-sm btn-ghost' data-del='" + escapeHtml(f.Name) + "'>✕</button>" +
        "</div>";
      row.querySelector("[data-del]").onclick = function () {
        fetch("/api/files?bucket=" + bucket + "&name=" + encodeURIComponent(f.Name), { method: "DELETE" })
          .then(refreshFiles);
      };
      container.appendChild(row);
    });
  }

  function uploadSharedFiles(fileList) {
    Array.prototype.forEach.call(fileList, function (file) {
      fetch("/api/files/upload?bucket=shared&name=" + encodeURIComponent(file.name), {
        method: "POST",
        body: file
      }).then(function () {
        toast("Đã chia sẻ: " + file.name);
        refreshFiles();
      });
    });
  }

  function updateClipboardView(text, recordHistory) {
    els.clipTextarea.value = text;
    if (recordHistory && text && clipHistory[0] !== text) {
      clipHistory.unshift(text);
      if (clipHistory.length > 15) clipHistory.pop();
      els.clipHistory.innerHTML = "";
      clipHistory.forEach(function (item) {
        var div = document.createElement("div");
        div.className = "clip-item";
        div.textContent = item;
        div.onclick = function () {
          els.clipTextarea.value = item;
          if (ws && ws.readyState === 1) ws.send(JSON.stringify({ type: "clipboard_push", text: item }));
          toast("Đã đẩy clipboard sang điện thoại!");
        };
        els.clipHistory.appendChild(div);
      });
    }
  }

  function refreshAdb() {
    fetch("/api/adb/status").then(function (r) { return r.json(); }).then(renderAdbStatus);
  }

  function renderAdbStatus(st) {
    adbStatusCache = st;
    els.adbAvailText.textContent = st.AdbAvailable ? ("✓ Sẵn sàng (" + st.AdbPath + ")") : "✕ Chưa thấy adb.exe";
    els.scrcpyAvailText.textContent = st.ScrcpyAvailable ? ("✓ Sẵn sàng (" + st.ScrcpyPath + ")") : "✕ Chưa thấy scrcpy.exe";

    var needInstall = !st.AdbAvailable || !st.ScrcpyAvailable;
    els.btnStageInstallAdb.style.display = needInstall ? "inline-block" : "none";
    els.btnTabInstallAdb.style.display = needInstall ? "inline-block" : "none";
    els.btnStageInstallAdb.disabled = !!st.Installing;
    els.btnTabInstallAdb.disabled = !!st.Installing;
    if (st.Installing) {
      els.adbInstallProgressText.textContent = st.LastMessage || ("Đang cài đặt " + (st.InstallProgress || 0) + "%...");
    } else if (st.LastMessage && needInstall) {
      els.adbInstallProgressText.textContent = st.LastMessage;
    } else if (!needInstall) {
      els.adbInstallProgressText.textContent = "";
    }

    var devs = st.Devices || [];
    var prevSerial = els.stageAdbDeviceSelect.value;
    els.stageAdbDeviceSelect.innerHTML = "";

    // Show wireless pairing/connect helper card when ADB is installed & (no device connected or user toggled it)
    els.wirelessAdbCard.style.display = (st.AdbAvailable && (devs.length === 0 || forceShowWireless)) ? "flex" : "none";
    els.btnToggleWirelessPanel.style.display = (st.AdbAvailable && devs.length > 0) ? "inline-block" : "none";
    els.btnToggleWirelessPanel.textContent = forceShowWireless ? "▴ Ẩn thêm máy" : "➕ Máy khác";
    if (st.UsbDiagnostic) {
      els.usbDiagWarn.style.display = "block";
      els.usbDiagWarn.textContent = "⚠️ " + st.UsbDiagnostic;
    } else {
      els.usbDiagWarn.style.display = "none";
    }

    var mdns = st.MdnsServices || [];
    els.mdnsDetectedList.innerHTML = "";
    mdns.forEach(function (svc) {
      var chip = document.createElement("button");
      chip.className = "mdns-chip";
      chip.textContent = (svc.IsPairing ? "🔗 Pair: " : "⚡ Kết nối ngay: ") + svc.HostPort;
      chip.onclick = function () {
        if (svc.IsPairing) {
          els.stagePairHost.value = svc.HostPort;
          els.stagePairCode.focus();
        } else {
          els.stageConnectHost.value = svc.HostPort;
          connectWirelessAndShow(svc.HostPort);
        }
      };
      els.mdnsDetectedList.appendChild(chip);
    });

    if (!devs.length) {
      var emptyOpt = document.createElement("option");
      emptyOpt.value = "";
      emptyOpt.textContent = needInstall ? "Chưa cài ADB/scrcpy" : "Chưa có Android cắm USB/Wi-Fi";
      els.stageAdbDeviceSelect.appendChild(emptyOpt);
      els.btnStageLaunchScrcpy.style.display = "none";
      els.btnStageWebStream.style.display = "none";
      els.btnStageDisconnectAdb.style.display = "none";
      els.adbDevicesList.innerHTML = '<div class="empty-hint">Chưa có thiết bị Android nào đang bật USB Debugging.</div>';
      return;
    }

    devs.forEach(function (d) {
      var opt = document.createElement("option");
      opt.value = d.Serial;
      opt.textContent = "📱 " + d.Model + " (" + d.Transport + " • " + d.ScreenWidth + "×" + d.ScreenHeight + ")";
      els.stageAdbDeviceSelect.appendChild(opt);
    });
    if (prevSerial) els.stageAdbDeviceSelect.value = prevSerial;

    els.btnStageLaunchScrcpy.style.display = st.ScrcpyAvailable ? "inline-block" : "none";
    els.btnStageWebStream.style.display = st.AdbAvailable ? "inline-block" : "none";
    els.btnStageDisconnectAdb.style.display = "inline-block";
    els.btnStageWebStream.textContent = st.WebStreamRunning ? "⏹ Dừng chiếu Web" : "📺 Chiếu & Chạm tại đây";

    els.adbDevicesList.innerHTML = "";
    devs.forEach(function (d) {
      var row = document.createElement("div");
      row.className = "file-row";
      row.innerHTML =
        "<div><strong>" + escapeHtml(d.Model) + "</strong> <span class='pin-badge'>" + escapeHtml(d.Transport) + "</span>" +
        "<div class='file-sub mono'>" + escapeHtml(d.Serial) + " • " + escapeHtml(d.State) + "</div></div>" +
        "<div class='row-gap'>" +
        "<button class='btn btn-sm btn-ghost' data-wifi>Bật Wi-Fi 5555</button>" +
        "<button class='btn btn-sm btn-primary' data-mirror>▶ Mirror 60fps</button>" +
        "</div>";
      row.querySelector("[data-wifi]").onclick = function () {
        fetch("/api/adb/tcpip", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ serial: d.Serial })
        }).then(function (r) { return r.json(); }).then(function (res) {
          toast(res.message || "Đã gửi lệnh tcpip 5555");
        });
      };
      row.querySelector("[data-mirror]").onclick = function () {
        fetch("/api/adb/launch", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ serial: d.Serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked })
        }).then(function (r) { return r.json(); }).then(function (res) {
          toast(res.ok ? "Đang mở cửa sổ Android 60fps!" : (res.status && res.status.LastMessage || "Lỗi scrcpy"));
        });
      };
      els.adbDevicesList.appendChild(row);
    });
  }

  function escapeHtml(s) {
    return String(s || "").replace(/[&<>"']/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c];
    });
  }

  // Bind UI events
  els.ipSelect.onchange = function () { selectedIp = els.ipSelect.value; updateQrAndUrl(); };
  els.btnCopyUrl.onclick = function () {
    navigator.clipboard && navigator.clipboard.writeText(els.mobileUrlInput.value);
    toast("Đã copy link kết nối điện thoại!");
  };
  els.btnRotatePin.onclick = function () {
    fetch("/api/pin/rotate", { method: "POST" }).then(function () {
      toast("Đã tạo mã PIN mới!");
    });
  };
  els.chkPinRequired.onchange = function () { postSettings({ pinRequired: els.chkPinRequired.checked }); };
  els.monitorSelect.onchange = function () { postSettings({ monitorIndex: Number(els.monitorSelect.value) }); };
  els.qualityRange.oninput = function () { els.qualityVal.textContent = els.qualityRange.value + "%"; };
  els.qualityRange.onchange = function () { postSettings({ quality: Number(els.qualityRange.value) }); };
  els.maxWidthSelect.onchange = function () { postSettings({ maxWidth: Number(els.maxWidthSelect.value) }); };
  els.fpsSelect.onchange = function () { postSettings({ targetFps: Number(els.fpsSelect.value) }); };
  els.btnPauseStream.onclick = function () {
    var paused = statusData && statusData.stream ? !statusData.stream.paused : true;
    postSettings({ paused: paused });
  };
  els.btnPinDesktop.onclick = function () {
    fetch("/api/shortcut/desktop", { method: "POST" })
      .then(function (r) { return r.json(); })
      .then(function (res) {
        toast(res.ok ? "Đã tạo Shortcut ngoài Desktop!" : ("Lỗi: " + (res.error || "Không tạo được")));
      });
  };
  els.btnToggleHttps.onclick = function () {
    toast("Đang khởi tạo chứng chỉ SSL nội bộ...");
    fetch("/api/https/enable", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.ok) {
        toast("HTTPS LAN đã bật ở port " + res.httpsPort + "! Quét lại QR để dùng Camera/Screen trên ĐT.");
        fetch("/api/info").then(function (r) { return r.json(); }).then(applyStatus);
      } else {
        toast("Không thể bật HTTPS: " + (res.error || "Unknown"));
      }
    });
  };

  document.querySelectorAll("[data-preset]").forEach(function (btn) {
    btn.onclick = function () {
      document.querySelectorAll("[data-preset]").forEach(function (b) { b.classList.remove("active"); });
      btn.classList.add("active");
      var p = btn.getAttribute("data-preset");
      if (p === "smooth") postSettings({ quality: 45, maxWidth: 1280, targetFps: 45 });
      else if (p === "sharp") postSettings({ quality: 82, maxWidth: 1920, targetFps: 24 });
      else postSettings({ quality: 62, maxWidth: 1280, targetFps: 24 });
    };
  });

  document.querySelectorAll(".tab-btn").forEach(function (btn) {
    btn.onclick = function () {
      document.querySelectorAll(".tab-btn").forEach(function (b) { b.classList.remove("active"); });
      document.querySelectorAll(".tab-panel").forEach(function (p) { p.classList.remove("active"); });
      btn.classList.add("active");
      document.getElementById("tab-" + btn.getAttribute("data-tab")).classList.add("active");
      if (btn.getAttribute("data-tab") === "files") refreshFiles();
      if (btn.getAttribute("data-tab") === "adb") refreshAdb();
    };
  });

  function updateMirrorTransform() {
    els.phoneMirrorCanvas.style.transform = (mirrorFlip ? "scaleX(-1) " : "") + "rotate(" + mirrorRot + "deg)";
  }
  els.btnMirrorFlip.onclick = function () { mirrorFlip = !mirrorFlip; updateMirrorTransform(); };
  els.btnMirrorRotate.onclick = function () { mirrorRot = (mirrorRot + 90) % 360; updateMirrorTransform(); };
  els.btnCopyObsStream.onclick = function () {
    var port = (statusData && statusData.httpPort) ? statusData.httpPort : (location.port || 9876);
    var url = "http://127.0.0.1:" + port + "/stream/phone.mjpeg";
    if (navigator.clipboard) navigator.clipboard.writeText(url);
    toast("Đã copy link MJPEG cho OBS Studio: " + url);
  };
  els.btnMirrorFullscreen.onclick = function () {
    if (els.mirrorViewport.requestFullscreen) els.mirrorViewport.requestFullscreen();
  };
  els.btnMirrorSnapshot.onclick = function () {
    if (!lastMirrorBlob) { toast("Chưa có khung hình điện thoại để chụp."); return; }
    fetch("/api/snapshot", { method: "POST", body: lastMirrorBlob }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.ok) toast("Đã lưu ảnh chụp vào ReceivedFiles: " + res.name);
    });
  };

  els.sharedDropzone.onclick = function () { els.sharedFileInput.click(); };
  els.sharedFileInput.onchange = function () { uploadSharedFiles(els.sharedFileInput.files); };
  els.sharedDropzone.ondragover = function (e) { e.preventDefault(); els.sharedDropzone.classList.add("dragover"); };
  els.sharedDropzone.ondragleave = function () { els.sharedDropzone.classList.remove("dragover"); };
  els.sharedDropzone.ondrop = function (e) {
    e.preventDefault();
    els.sharedDropzone.classList.remove("dragover");
    uploadSharedFiles(e.dataTransfer.files);
  };
  els.btnOpenReceived.onclick = function () { fetch("/api/open-folder?bucket=received", { method: "POST" }); };
  els.btnOpenShared.onclick = function () { fetch("/api/open-folder?bucket=shared", { method: "POST" }); };

  els.btnPushClip.onclick = function () {
    if (ws && ws.readyState === 1) {
      ws.send(JSON.stringify({ type: "clipboard_push", text: els.clipTextarea.value }));
      toast("Đã đẩy clipboard sang điện thoại!");
    }
  };
  els.btnCopyClipLocal.onclick = function () {
    navigator.clipboard && navigator.clipboard.writeText(els.clipTextarea.value);
    toast("Đã copy!");
  };

  function showAdbFeedback(ok, text) {
    els.adbFeedbackBanner.style.display = text ? "block" : "none";
    els.adbFeedbackBanner.className = "adb-feedback " + (ok ? "ok" : "err");
    els.adbFeedbackBanner.textContent = text || "";
  }

  function connectWirelessAndShow(hostVal) {
    if (!hostVal || !hostVal.trim()) {
      showAdbFeedback(false, "Hãy nhập IP:Cổng kết nối hiển thị ở mục Gỡ lỗi không dây trên điện thoại.");
      return;
    }
    showAdbFeedback(true, "Đang kết nối tới " + hostVal.trim() + "...");
    fetch("/api/adb/connect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host: hostVal.trim() })
    })
      .then(function (r) { return r.json().then(function (d) { return { statusCode: r.status, data: d }; }); })
      .then(function (wrap) {
        var res = wrap.data || {};
        if (wrap.statusCode !== 200) {
          var errMsg = res.error || "Chỉ hỗ trợ điều khiển ADB từ Dashboard trên Laptop (127.0.0.1).";
          showAdbFeedback(false, "✕ " + errMsg);
          toast(errMsg);
          return;
        }
        if (res.status) renderAdbStatus(res.status);
        var devs = (res.status && res.status.Devices) ? res.status.Devices : [];
        if (res.ok && devs.length > 0) {
          showAdbFeedback(true, "✓ " + (res.message || "Kết nối thành công!") + " Đang mở màn hình điện thoại...");
          toast("✓ Đã kết nối! Đang chiếu màn hình ĐT lên Stage...");
          var targetSerial = devs[0].Serial;
          fetch("/api/adb/web-stream", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ active: true, serial: targetSerial })
          }).then(function (r2) { return r2.json(); }).then(function (r2d) {
            if (r2d.status) renderAdbStatus(r2d.status);
          });
        } else {
          var failTxt = res.message || "Không kết nối được. Hãy kiểm tra lại số cổng trên màn hình Gỡ lỗi không dây (cổng sẽ đổi mỗi lần bật lại).";
          showAdbFeedback(false, "✕ " + failTxt);
          toast(failTxt);
        }
      })
      .catch(function (e) {
        showAdbFeedback(false, "✕ Lỗi kết nối API: " + e.message);
      });
  }

  els.btnRefreshAdb.onclick = refreshAdb;
  els.btnStageRefreshAdb.onclick = refreshAdb;
  els.btnStagePair.onclick = function () {
    var host = els.stagePairHost.value.trim();
    var code = els.stagePairCode.value.trim();
    showAdbFeedback(true, "Đang ghép đôi với " + host + "...");
    fetch("/api/adb/pair", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host: host, code: code })
    })
      .then(function (r) { return r.json().then(function (d) { return { statusCode: r.status, data: d }; }); })
      .then(function (wrap) {
        var res = wrap.data || {};
        if (wrap.statusCode !== 200) {
          showAdbFeedback(false, "✕ " + (res.error || "Lỗi xác thực"));
          return;
        }
        if (res.status) renderAdbStatus(res.status);
        if (res.ok) {
          showAdbFeedback(true, "✓ " + res.message + " — Bây giờ hãy kiểm tra IP:Cổng ở bước 2 rồi bấm '⚡ Kết nối'!");
          toast("✓ Ghép đôi thành công! Đang quét cổng kết nối...");
          setTimeout(function () {
            fetch("/api/adb/status").then(function (r) { return r.json(); }).then(function (st) {
              renderAdbStatus(st);
              var devs = st.Devices || [];
              if (devs.length > 0 && !st.WebStreamRunning) {
                fetch("/api/adb/web-stream", {
                  method: "POST",
                  headers: { "Content-Type": "application/json" },
                  body: JSON.stringify({ active: true, serial: devs[0].Serial })
                });
              }
            });
          }, 900);
        } else {
          showAdbFeedback(false, "✕ Ghép đôi thất bại: " + (res.message || "Sai mã 6 số hoặc cổng ghép đôi đã hết hạn."));
          toast("Ghép đôi thất bại!");
        }
      });
  };
  els.btnStageConnect.onclick = function () {
    connectWirelessAndShow(els.stageConnectHost.value);
  };
  els.btnAdbConnect.onclick = function () {
    connectWirelessAndShow(els.adbWifiIp.value);
  };

  function sendAdbInput(payload) {
    payload.serial = els.stageAdbDeviceSelect.value || "";
    if (!adbStatusCache || !adbStatusCache.AdbAvailable) {
      toast("Hãy cài ADB + scrcpy và cắm điện thoại Android (USB Debugging) để điều khiển!");
      return;
    }
    if (!adbStatusCache.Devices || !adbStatusCache.Devices.length) {
      toast("Chưa thấy điện thoại Android kết nối ADB.");
      return;
    }
    if (ws && ws.readyState === 1) {
      payload.type = "adb_input";
      ws.send(JSON.stringify(payload));
    } else {
      fetch("/api/adb/input", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload)
      });
    }
  }

  function triggerInstallAdb() {
    toast("Đang bắt đầu tải ADB + scrcpy chính chủ từ GitHub...");
    fetch("/api/adb/install", { method: "POST" })
      .then(function (r) { return r.json(); })
      .then(function (res) {
        if (res.status) renderAdbStatus(res.status);
      });
  }

  els.btnStageInstallAdb.onclick = triggerInstallAdb;
  els.btnTabInstallAdb.onclick = triggerInstallAdb;

  els.btnStageLaunchScrcpy.onclick = function () {
    var serial = els.stageAdbDeviceSelect.value || "";
    fetch("/api/adb/launch", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ serial: serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked })
    }).then(function (r) { return r.json(); }).then(function (res) {
      toast(res.ok ? "Đã mở cửa sổ điều khiển Android 60fps!" : (res.status && res.status.LastMessage || "Lỗi mở scrcpy"));
    });
  };

  els.btnStageWebStream.onclick = function () {
    var nextActive = !(adbStatusCache && adbStatusCache.WebStreamRunning);
    fetch("/api/adb/web-stream", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ active: nextActive, serial: els.stageAdbDeviceSelect.value || "" })
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.status) renderAdbStatus(res.status);
      if (!nextActive) {
        clearPhoneMirrorCanvas("Đã dừng chiếu màn hình ĐT");
      }
      toast(nextActive ? "Đang chiếu màn hình Android lên Stage..." : "Đã dừng chiếu Web ADB.");
    });
  };

  els.btnStageDisconnectAdb.onclick = function () {
    var serial = els.stageAdbDeviceSelect.value || "";
    forceShowWireless = false;
    fetch("/api/adb/disconnect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ serial: serial })
    }).then(function (r) { return r.json(); }).then(function (res) {
      clearPhoneMirrorCanvas("Đã thoát chế độ điều khiển điện thoại");
      if (res.status) renderAdbStatus(res.status);
      toast(res.message || "Đã ngắt kết nối thiết bị!");
    });
  };

  els.btnToggleWirelessPanel.onclick = function () {
    forceShowWireless = !forceShowWireless;
    if (adbStatusCache) renderAdbStatus(adbStatusCache);
  };

  // Interactive Tap & Swipe directly on Phone Mirror Canvas
  (function setupPhoneCanvasControl() {
    var downPos = null;
    var downPx = null;

    function normCanvasPos(clientX, clientY) {
      var rect = els.phoneMirrorCanvas.getBoundingClientRect();
      if (!rect.width || !rect.height) return null;
      return {
        x: Math.max(0, Math.min(1, (clientX - rect.left) / rect.width)),
        y: Math.max(0, Math.min(1, (clientY - rect.top) / rect.height))
      };
    }

    function showDeskRipple(clientX, clientY) {
      var vRect = els.mirrorViewport.getBoundingClientRect();
      els.deskRipple.style.left = (clientX - vRect.left) + "px";
      els.deskRipple.style.top = (clientY - vRect.top) + "px";
      els.deskRipple.classList.add("show");
      setTimeout(function () { els.deskRipple.classList.remove("show"); }, 250);
    }

    els.phoneMirrorCanvas.addEventListener("mousedown", function (e) {
      downPos = normCanvasPos(e.clientX, e.clientY);
      downPx = { x: e.clientX, y: e.clientY };
    });

    els.phoneMirrorCanvas.addEventListener("mouseup", function (e) {
      if (!downPos || !downPx) return;
      var upPos = normCanvasPos(e.clientX, e.clientY);
      if (!upPos) return;
      var dist = Math.hypot(e.clientX - downPx.x, e.clientY - downPx.y);
      showDeskRipple(e.clientX, e.clientY);
      if (dist > 14) {
        sendAdbInput({ kind: "swipe", x1: downPos.x, y1: downPos.y, x2: upPos.x, y2: upPos.y, durationMs: 260 });
      } else {
        sendAdbInput({ kind: "tap", x: upPos.x, y: upPos.y });
      }
      downPos = null;
      downPx = null;
    });
  })();

  document.querySelectorAll("[data-adb-key]").forEach(function (btn) {
    btn.onclick = function () {
      sendAdbInput({ kind: "key", keyCode: Number(btn.getAttribute("data-adb-key")) });
    };
  });
  els.btnAdbSwipeUp.onclick = function () {
    sendAdbInput({ kind: "swipe", x1: 0.5, y1: 0.78, x2: 0.5, y2: 0.25, durationMs: 260 });
  };
  els.btnAdbSwipeDown.onclick = function () {
    sendAdbInput({ kind: "swipe", x1: 0.5, y1: 0.25, x2: 0.5, y2: 0.78, durationMs: 260 });
  };
  els.btnAdbSendText.onclick = function () {
    if (!els.adbTextInput.value) return;
    sendAdbInput({ kind: "text", text: els.adbTextInput.value });
    els.adbTextInput.value = "";
  };
  els.btnAdbOpenUrl.onclick = function () {
    if (!els.adbTextInput.value) return;
    sendAdbInput({ kind: "url", url: els.adbTextInput.value });
    toast("Đã gửi lệnh mở link trên Điện thoại!");
  };

  function updateActiveWindow(w) {
    if (!w) return;
    els.activeWindowBadge.textContent = "App đang mở: " + (w.ProcessName || "Desktop") + " → Profile tự động: " + (w.Profile || "Default");
  }

  function renderDeckStudio() {
    var list = deckButtons.filter(function (b) { return (b.Profile || "Default") === selectedDeckProfile; });
    if (!list.length) {
      els.deckPreviewGrid.innerHTML = '<div class="empty-hint">Chưa có nút nào trong profile ' + escapeHtml(selectedDeckProfile) + '. Hãy thêm ở dưới!</div>';
      return;
    }
    els.deckPreviewGrid.innerHTML = "";
    list.forEach(function (b) {
      var tile = document.createElement("div");
      tile.className = "deck-tile " + (b.Accent || "");
      tile.innerHTML =
        "<button class='d-del' title='Xóa nút'>✕</button>" +
        "<div class='d-ico'>" + escapeHtml(b.Icon) + "</div>" +
        "<div class='d-lbl'>" + escapeHtml(b.Label) + "</div>" +
        "<div class='d-val'>" + escapeHtml(b.ActionType + ": " + b.ActionValue) + "</div>";
      tile.onclick = function (e) {
        if (e.target && e.target.classList.contains("d-del")) return;
        if (ws && ws.readyState === 1) ws.send(JSON.stringify({ type: "deck_exec", id: b.Id }));
        toast("Đã chạy nút: " + b.Label);
      };
      tile.querySelector(".d-del").onclick = function (e) {
        e.stopPropagation();
        fetch("/api/deck?id=" + encodeURIComponent(b.Id), { method: "DELETE" })
          .then(function (r) { return r.json(); })
          .then(function (res) { if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); } });
      };
      els.deckPreviewGrid.appendChild(tile);
    });
  }

  function renderAndroidSync(bat, notifs, fresh) {
    if (bat && bat.Level >= 0) {
      els.batteryMetricPill.style.display = "flex";
      els.metricBattery.textContent = bat.Level + "%" + (bat.Charging ? " ⚡" : "");
      els.notifBatteryBadge.textContent = "Pin: " + bat.Level + "%" + (bat.Charging ? " (Đang sạc)" : "") + (bat.TemperatureC ? (" • " + bat.TemperatureC + "°C") : "");
    }
    var items = notifs || [];
    if (!items.length) {
      els.notifsList.innerHTML = '<div class="empty-hint">Chưa có thông báo mới từ điện thoại (hoặc chưa kết nối ADB).</div>';
    } else {
      els.notifsList.innerHTML = "";
      items.forEach(function (n) {
        var card = document.createElement("div");
        card.className = "notif-card";
        card.innerHTML =
          "<div class='notif-top'><span>" + escapeHtml(n.AppLabel || n.PackageName) + "</span><span>" + escapeHtml(n.SeenAt || "") + "</span></div>" +
          "<div class='notif-title'>" + escapeHtml(n.Title || "(Không tiêu đề)") + "</div>" +
          "<div class='notif-body'>" + escapeHtml(n.Text || "") + "</div>";
        els.notifsList.appendChild(card);
      });
    }
    if (fresh && fresh.length) {
      var latest = fresh[0];
      toast("🔔 [" + (latest.AppLabel || "ĐT") + "] " + (latest.Title || "") + ": " + (latest.Text || ""));
    }
  }

  document.querySelectorAll("[data-dprof]").forEach(function (btn) {
    btn.onclick = function () {
      document.querySelectorAll("[data-dprof]").forEach(function (b) { b.classList.remove("active"); });
      btn.classList.add("active");
      selectedDeckProfile = btn.getAttribute("data-dprof");
      renderDeckStudio();
    };
  });

  els.btnDeckAdd.onclick = function () {
    var payload = {
      Profile: selectedDeckProfile,
      Icon: els.deckNewIcon.value || "⚡",
      Label: els.deckNewLabel.value || "Nút mới",
      ActionType: els.deckNewType.value || "combo",
      ActionValue: els.deckNewValue.value || "",
      Accent: els.deckNewAccent.value || ""
    };
    fetch("/api/deck/save", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); }
      els.deckNewLabel.value = "";
      els.deckNewValue.value = "";
      toast("Đã thêm nút vào " + selectedDeckProfile + "!");
    });
  };

  els.btnDeckReset.onclick = function () {
    fetch("/api/deck/reset", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); }
      toast("Đã khôi phục Stream Deck mặc định!");
    });
  };

  els.btnNotifOpenPhone.onclick = function () {
    var serial = els.stageAdbDeviceSelect.value || "";
    fetch("/api/adb/launch", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ serial: serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked })
    }).then(function (r) { return r.json(); }).then(function (res) {
      toast(res.ok ? "Đang mở cửa sổ điều khiển ĐT!" : "Chưa có thiết bị Android ADB sẵn sàng.");
    });
  };

  function renderEdgeState(st) {
    if (!st) return;
    els.btnEdgeSwitch.textContent = st.enabled ? "🖱️ Xuyên mép: BẬT" : "🖱️ Xuyên mép: Tắt";
    els.btnEdgeSwitch.classList.toggle("btn-accent", !!st.enabled);
    if (st.inPhone) {
      var rect = els.phoneMirrorCanvas.getBoundingClientRect();
      var vRect = els.mirrorViewport.getBoundingClientRect();
      if (rect.width > 10 && rect.height > 10) {
        els.edgeVirtualCursor.style.display = "block";
        els.edgeVirtualCursor.style.left = (rect.left - vRect.left + (st.vx || 0.5) * rect.width) + "px";
        els.edgeVirtualCursor.style.top = (rect.top - vRect.top + (st.vy || 0.5) * rect.height) + "px";
      }
    } else {
      els.edgeVirtualCursor.style.display = "none";
    }
  }

  function updateEdgeConfig(enabled) {
    fetch("/api/edge/config", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        enabled: enabled,
        edge: els.edgeSideSelect.value || "right",
        serial: els.stageAdbDeviceSelect.value || ""
      })
    }).then(function (r) { return r.json(); }).then(function (res) {
      toast(res.enabled ? ("Đã bật Kéo chuột xuyên mép (" + res.edge + "). Di chuột chạm mép để sang ĐT, bấm ESC để về!") : "Đã tắt Kéo chuột xuyên mép.");
    });
  }

  els.btnEdgeSwitch.onclick = function () {
    var next = !(statusData && statusData.edgeSwitch && statusData.edgeSwitch.enabled);
    updateEdgeConfig(next);
  };
  els.edgeSideSelect.onchange = function () {
    if (statusData && statusData.edgeSwitch && statusData.edgeSwitch.enabled) {
      updateEdgeConfig(true);
    }
  };

  els.chkKeepAwake.onchange = function () {
    fetch("/api/power/config", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ keepAwake: els.chkKeepAwake.checked })
    }).then(function () { toast(els.chkKeepAwake.checked ? "Đã bật giữ màn hình PC luôn sáng!" : "Đã tắt Keep-Awake."); });
  };
  els.chkProximityLock.onchange = function () {
    fetch("/api/power/config", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ proximityLock: els.chkProximityLock.checked, delaySec: 15 })
    }).then(function () { toast(els.chkProximityLock.checked ? "Đã bật Tự khóa PC sau 15s khi ĐT mất kết nối!" : "Đã tắt Proximity Auto-Lock."); });
  };

  function runOcr(target) {
    toast("Đang quét chữ (" + target + ")...");
    fetch("/api/ocr/scan", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ target: target, copyToClipboard: true })
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.text) {
        els.ocrResultText.value = res.text;
        toast("Đã tách chữ & đẩy vào Clipboard 2 chiều!");
      } else {
        toast(res.error || "Không tìm thấy chữ nào trong khung hình.");
      }
    });
  }

  function refreshAiModels() {
    fetch("/api/ai/status").then(function (r) { return r.json(); }).then(function (st) {
      els.aiModelSelect.innerHTML = "";
      var models = st.models || [];
      if (!st.online || !models.length) {
        var opt = document.createElement("option");
        opt.value = "";
        opt.textContent = st.online ? "Chưa có model Ollama" : "Ollama chưa chạy (11434)";
        els.aiModelSelect.appendChild(opt);
        return;
      }
      models.forEach(function (m) {
        var opt = document.createElement("option");
        opt.value = m;
        opt.textContent = m;
        els.aiModelSelect.appendChild(opt);
      });
    });
  }

  function askAi(promptText) {
    var model = els.aiModelSelect.value;
    if (!model) { toast("Hãy bật ứng dụng Ollama trên máy để dùng AI nội bộ!"); return; }
    els.aiAnswerText.value = "Đang suy nghĩ với " + model + "...";
    fetch("/api/ai/ask", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ model: model, prompt: promptText, context: els.ocrResultText.value })
    }).then(function (r) { return r.json(); }).then(function (res) {
      els.aiAnswerText.value = res.ok ? (res.answer || "") : (res.error || "Lỗi gọi Ollama");
    });
  }

  els.btnOcrLaptop.onclick = function () { runOcr("laptop"); };
  els.btnOcrPhone.onclick = function () { runOcr("phone"); };
  els.btnOcrCopy.onclick = function () {
    if (navigator.clipboard) navigator.clipboard.writeText(els.ocrResultText.value);
    toast("Đã copy!");
  };
  els.btnAiRefresh.onclick = refreshAiModels;
  els.btnAiAsk.onclick = function () {
    if (!els.aiPromptInput.value.trim()) return;
    askAi(els.aiPromptInput.value.trim());
  };
  document.querySelectorAll("[data-aiprompt]").forEach(function (btn) {
    btn.onclick = function () { askAi(btn.getAttribute("data-aiprompt")); };
  });

  function renderTunnelStatus(t) {
    if (!t) return;
    if (t.installing) {
      els.tunnelStatusLabel.textContent = "⏳ Đang tải cloudflared.exe...";
      els.btnTunnelToggle.disabled = true;
    } else if (t.running) {
      els.tunnelStatusLabel.textContent = t.publicUrl ? ("🟢 Online: " + t.publicUrl) : "🟡 Đang mở đường hầm...";
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "⏹ Tắt Tunnel";
    } else if (!t.available) {
      els.tunnelStatusLabel.textContent = "🌐 Chưa có cloudflared.exe";
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "⬇ Tải & Bật 4G";
    } else {
      els.tunnelStatusLabel.textContent = "🌐 Tunnel 4G: Đang tắt";
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "🌐 Bật Tunnel 4G";
    }
  }

  function renderPowerTimer(pt) {
    if (!pt || !pt.remainingSeconds || pt.remainingSeconds <= 0) {
      els.powerTimerPill.style.display = "none";
      els.btnCancelPowerTimer.style.display = "none";
      return;
    }
    var m = Math.floor(pt.remainingSeconds / 60);
    var s = pt.remainingSeconds % 60;
    els.powerTimerPill.style.display = "flex";
    els.btnCancelPowerTimer.style.display = "inline-block";
    els.metricPowerTimer.textContent = (pt.action || "sleep").toUpperCase() + " " + m + ":" + (s < 10 ? "0" + s : s);
  }

  function renderAuditLog(entries) {
    if (!entries || !entries.length) {
      els.auditLogList.innerHTML = '<div class="empty-hint">Chưa có sự kiện nào.</div>';
      return;
    }
    els.auditLogList.innerHTML = "";
    entries.forEach(function (e) {
      var card = document.createElement("div");
      card.className = "notif-card";
      card.innerHTML =
        "<div class='notif-top'><span>" + escapeHtml(e.Event) + "</span><span>" + escapeHtml(e.Time) + "</span></div>" +
        "<div class='notif-body'>" + escapeHtml(e.Detail) + "</div>";
      els.auditLogList.appendChild(card);
    });
  }

  document.querySelectorAll("[data-qrmode]").forEach(function (b) {
    b.onclick = function () {
      document.querySelectorAll("[data-qrmode]").forEach(function (x) { x.classList.remove("active"); });
      b.classList.add("active");
      qrMode = b.getAttribute("data-qrmode");
      updateQrAndUrl();
    };
  });

  els.btnTunnelToggle.onclick = function () {
    var t = statusData && statusData.tunnel;
    if (t && t.running) {
      fetch("/api/tunnel/stop", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        if (statusData) statusData.tunnel = res.tunnel;
        renderTunnelStatus(res.tunnel);
        updateQrAndUrl();
        toast("Đã tắt Cloudflare Tunnel.");
      });
    } else if (!t || !t.available) {
      toast("Đang tải cloudflared.exe (~30MB)...");
      fetch("/api/tunnel/install", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.tunnel) renderTunnelStatus(res.tunnel);
      });
    } else {
      toast("Đang mở Tunnel Từ Xa (tự bật bảo mật PIN)...");
      fetch("/api/tunnel/start", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        if (statusData) statusData.tunnel = res.tunnel;
        renderTunnelStatus(res.tunnel);
        qrMode = "tunnel";
        document.querySelectorAll("[data-qrmode]").forEach(function (x) { x.classList.toggle("active", x.getAttribute("data-qrmode") === "tunnel"); });
        updateQrAndUrl();
      });
    }
  };

  els.btnPanicReset.onclick = function () {
    fetch("/api/security/panic", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
      toast("🚨 Đã ngắt " + (res.kicked || 0) + " thiết bị & đổi sang PIN mới: " + (res.pin || ""));
    });
  };

  document.querySelectorAll("[data-pwr]").forEach(function (b) {
    b.onclick = function () {
      var act = b.getAttribute("data-pwr");
      var mins = Number(b.getAttribute("data-mins") || 0);
      fetch("/api/power/timer", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ action: act, minutes: mins })
      }).then(function () {
        toast(mins > 0 ? ("⏰ Đã hẹn giờ " + act + " sau " + mins + " phút") : ("Đã thực thi: " + act));
      });
    };
  });

  function cancelPowerTimer() {
    fetch("/api/power/timer", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ cancel: true })
    }).then(function () { toast("Đã hủy hẹn giờ nguồn!"); });
  }
  els.btnCancelPowerTimer.onclick = cancelPowerTimer;
  els.powerTimerPill.onclick = cancelPowerTimer;

  setInterval(refreshAdb, 5000);

  connectWs();
  refreshFiles();
  refreshAdb();
  refreshAiModels();
})();
