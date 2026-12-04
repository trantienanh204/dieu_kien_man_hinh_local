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
    toastContainer: document.getElementById("toastContainer")
  };

  var adbStatusCache = null;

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
        } else if (msg.type === "adb_install") {
          els.adbInstallProgressText.textContent = msg.message || "";
          if (msg.status) renderAdbStatus(msg.status);
          if (!msg.installing && msg.progress === 100) toast("Đã cài xong ADB + scrcpy!");
        } else if (msg.type === "phone_mirror_meta") {
          if (!msg.active) {
            els.mirrorEmptyOverlay.style.display = "flex";
            els.phoneMirrorDot.classList.add("off");
            els.phoneMirrorLabel.textContent = "Luồng điện thoại đã dừng";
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
          "<span class='mono'>" + (c.framesSent || 0) + " frames</span>";
        els.clientsList.appendChild(row);
      });
    }
  }

  function updateQrAndUrl() {
    if (!statusData) return;
    var ip = els.ipSelect.value || "127.0.0.1";
    var useHttps = statusData.httpsRunning;
    var scheme = useHttps ? "https" : "http";
    var port = useHttps ? statusData.httpsPort : statusData.httpPort;
    var pinPart = statusData.pinRequired && statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "";
    var url = scheme + "://" + ip + ":" + port + "/mobile" + pinPart;
    els.mobileUrlInput.value = url;
    els.qrContainer.innerHTML = window.NexQR.renderSvg(url, 196);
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

    // Show wireless pairing/connect helper card when ADB is installed & no device connected yet
    els.wirelessAdbCard.style.display = (st.AdbAvailable && devs.length === 0) ? "flex" : "none";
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
      chip.textContent = (svc.IsPairing ? "🔗 Tìm thấy Pair: " : "⚡ Tìm thấy Connect: ") + svc.HostPort;
      chip.onclick = function () {
        if (svc.IsPairing) {
          els.stagePairHost.value = svc.HostPort;
          els.stagePairCode.focus();
        } else {
          els.stageConnectHost.value = svc.HostPort;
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

  els.btnRefreshAdb.onclick = refreshAdb;
  els.btnStageRefreshAdb.onclick = refreshAdb;
  els.btnStagePair.onclick = function () {
    fetch("/api/adb/pair", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host: els.stagePairHost.value, code: els.stagePairCode.value })
    }).then(function (r) { return r.json(); }).then(function (res) {
      toast(res.message || "Đã gửi lệnh ghép đôi ADB");
      if (res.status) renderAdbStatus(res.status);
    });
  };
  els.btnStageConnect.onclick = function () {
    fetch("/api/adb/connect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host: els.stageConnectHost.value })
    }).then(function (r) { return r.json(); }).then(function (res) {
      toast(res.message || "Đã gửi lệnh kết nối ADB");
      if (res.status) renderAdbStatus(res.status);
    });
  };
  els.btnAdbConnect.onclick = function () {
    fetch("/api/adb/connect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host: els.adbWifiIp.value })
    }).then(function (r) { return r.json(); }).then(function (res) {
      toast(res.message || "Đã gửi lệnh ADB connect");
      if (res.status) renderAdbStatus(res.status);
    });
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
      toast(nextActive ? "Đang chiếu màn hình Android lên Stage..." : "Đã dừng chiếu Web ADB.");
    });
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

  setInterval(refreshAdb, 5000);

  connectWs();
  refreshFiles();
  refreshAdb();
})();
