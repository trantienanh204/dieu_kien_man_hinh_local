(function () {
  "use strict";

  var params = new URLSearchParams(location.search);
  var pin = params.get("pin") || localStorage.getItem("nexlink_pin") || "";
  var ws = null;
  var activeMode = "screen";
  var dragMode = false;
  var hudCollapsed = false;
  var currentMonitor = 0;
  var monitorCount = 1;
  var pcFrameCount = 0;
  var pcFpsTimer = Date.now();
  var castStream = null;
  var castTimer = null;

  var els = {
    pinOverlay: document.getElementById("pinOverlay"),
    pinInput: document.getElementById("pinInput"),
    pinPromptText: document.getElementById("pinPromptText"),
    btnPinSubmit: document.getElementById("btnPinSubmit"),
    hudTop: document.getElementById("hudTop"),
    bottomDock: document.getElementById("bottomDock"),
    screenToolbar: document.getElementById("screenToolbar"),
    btnHudCollapse: document.getElementById("btnHudCollapse"),
    btnHudExpand: document.getElementById("btnHudExpand"),
    mWsDot: document.getElementById("mWsDot"),
    mStatusText: document.getElementById("mStatusText"),
    mLatencyPill: document.getElementById("mLatencyPill"),
    mFpsPill: document.getElementById("mFpsPill"),
    pcCanvas: document.getElementById("pcCanvas"),
    screenWrap: document.getElementById("screenWrap"),
    touchRipple: document.getElementById("touchRipple"),
    btnToggleKeyboard: document.getElementById("btnToggleKeyboard"),
    kbdDrawer: document.getElementById("kbdDrawer"),
    remoteTextInput: document.getElementById("remoteTextInput"),
    btnSendText: document.getElementById("btnSendText"),
    btnDragMode: document.getElementById("btnDragMode"),
    btnRightClickQuick: document.getElementById("btnRightClickQuick"),
    btnSwitchMonitor: document.getElementById("btnSwitchMonitor"),
    btnMobileFullscreen: document.getElementById("btnMobileFullscreen"),
    trackpadSurface: document.getElementById("trackpadSurface"),
    tpSensitivity: document.getElementById("tpSensitivity"),
    btnTpLeft: document.getElementById("btnTpLeft"),
    btnTpRight: document.getElementById("btnTpRight"),
    tpTextInput: document.getElementById("tpTextInput"),
    btnTpSendText: document.getElementById("btnTpSendText"),
    httpsWarnBox: document.getElementById("httpsWarnBox"),
    btnCastScreen: document.getElementById("btnCastScreen"),
    btnCastCamBack: document.getElementById("btnCastCamBack"),
    btnCastCamFront: document.getElementById("btnCastCamFront"),
    btnCastStop: document.getElementById("btnCastStop"),
    castVideo: document.getElementById("castVideo"),
    castCanvas: document.getElementById("castCanvas"),
    castStatusText: document.getElementById("castStatusText"),
    mobileUploadInput: document.getElementById("mobileUploadInput"),
    uploadStatus: document.getElementById("uploadStatus"),
    mobileSharedList: document.getElementById("mobileSharedList"),
    mobileClipText: document.getElementById("mobileClipText"),
    btnMobilePushClip: document.getElementById("btnMobilePushClip"),
    btnMobileCopyClip: document.getElementById("btnMobileCopyClip"),
    mToast: document.getElementById("mToast")
  };

  function toast(msg) {
    els.mToast.textContent = msg;
    els.mToast.classList.add("show");
    setTimeout(function () { els.mToast.classList.remove("show"); }, 2400);
  }

  function deviceLabel() {
    var ua = navigator.userAgent || "";
    if (/iPhone/i.test(ua)) return "iPhone";
    if (/iPad/i.test(ua)) return "iPad";
    if (/Android/i.test(ua)) return "Android";
    return "Mobile Web";
  }

  function verifyPinAndConnect(candidatePin) {
    fetch("/api/auth", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ pin: candidatePin })
    })
      .then(function (r) { return r.json(); })
      .then(function (res) {
        if (res.ok) {
          pin = candidatePin;
          localStorage.setItem("nexlink_pin", pin);
          els.pinOverlay.style.display = "none";
          connectWs();
        } else {
          els.pinOverlay.style.display = "grid";
          els.pinPromptText.textContent = "Mã PIN không đúng, vui lòng thử lại!";
        }
      })
      .catch(function () {
        els.pinOverlay.style.display = "grid";
      });
  }

  function connectWs() {
    if (ws) { try { ws.close(); } catch (e) {} }
    var proto = location.protocol === "https:" ? "wss://" : "ws://";
    var url = proto + location.host + "/ws?role=mobile&device=" + encodeURIComponent(deviceLabel()) + "&pin=" + encodeURIComponent(pin);
    ws = new WebSocket(url);
    ws.binaryType = "arraybuffer";

    ws.onopen = function () {
      els.mWsDot.classList.remove("off");
      els.mStatusText.textContent = "Đã kết nối Laptop";
      sendWs({ type: "stream_pref", wantsStream: activeMode === "screen" });
      refreshSharedFiles();
    };

    ws.onclose = function () {
      els.mWsDot.classList.add("off");
      els.mStatusText.textContent = "Mất kết nối, đang thử lại...";
      setTimeout(connectWs, 1800);
    };

    ws.onmessage = function (ev) {
      if (typeof ev.data === "string") {
        var msg = JSON.parse(ev.data);
        if (msg.type === "auth_error") {
          els.pinOverlay.style.display = "grid";
          els.pinPromptText.textContent = "PIN sai hoặc đã đổi trên Laptop";
          return;
        }
        if (msg.type === "welcome") {
          if (msg.status && msg.status.monitors) monitorCount = msg.status.monitors.length;
          if (msg.status && msg.status.stream) currentMonitor = msg.status.stream.monitorIndex || 0;
          if (typeof msg.clipboard === "string") els.mobileClipText.value = msg.clipboard;
        } else if (msg.type === "pong") {
          var rtt = Math.round(performance.now() - msg.t);
          els.mLatencyPill.textContent = rtt + " ms";
        } else if (msg.type === "clipboard_update") {
          els.mobileClipText.value = msg.text || "";
        } else if (msg.type === "files_updated") {
          refreshSharedFiles();
        }
        return;
      }

      var buf = new Uint8Array(ev.data);
      if (buf.length > 9 && buf[0] === 0x01) {
        renderLaptopFrame(buf.subarray(9));
      }
    };
  }

  function sendWs(obj) {
    if (ws && ws.readyState === 1) {
      ws.send(JSON.stringify(obj));
    }
  }

  setInterval(function () {
    if (ws && ws.readyState === 1) {
      sendWs({ type: "ping", t: performance.now() });
    }
  }, 2000);

  function renderLaptopFrame(jpegBytes) {
    var blob = new Blob([jpegBytes], { type: "image/jpeg" });
    var url = URL.createObjectURL(blob);
    var img = new Image();
    img.onload = function () {
      var c = els.pcCanvas;
      if (c.width !== img.width || c.height !== img.height) {
        c.width = img.width;
        c.height = img.height;
      }
      c.getContext("2d").drawImage(img, 0, 0);
      URL.revokeObjectURL(url);

      pcFrameCount++;
      var now = Date.now();
      if (now - pcFpsTimer >= 1000) {
        els.mFpsPill.textContent = pcFrameCount + " fps";
        pcFrameCount = 0;
        pcFpsTimer = now;
      }
    };
    img.src = url;
  }

  // Touch-to-Mouse mapping on Remote Screen Canvas
  (function setupScreenTouch() {
    var lastTap = 0;
    var pressTimer = null;
    var longPressed = false;
    var isDragging = false;
    var twoFingerLastY = null;

    function normCoords(clientX, clientY) {
      var rect = els.pcCanvas.getBoundingClientRect();
      if (!rect.width || !rect.height) return null;
      var x = (clientX - rect.left) / rect.width;
      var y = (clientY - rect.top) / rect.height;
      return {
        x: Math.max(0, Math.min(1, x)),
        y: Math.max(0, Math.min(1, y))
      };
    }

    function showRipple(clientX, clientY) {
      var wRect = els.screenWrap.getBoundingClientRect();
      els.touchRipple.style.left = (clientX - wRect.left) + "px";
      els.touchRipple.style.top = (clientY - wRect.top) + "px";
      els.touchRipple.classList.add("show");
      setTimeout(function () { els.touchRipple.classList.remove("show"); }, 260);
    }

    els.pcCanvas.addEventListener("touchstart", function (e) {
      e.preventDefault();
      if (e.touches.length === 2) {
        clearTimeout(pressTimer);
        twoFingerLastY = (e.touches[0].clientY + e.touches[1].clientY) / 2;
        return;
      }
      if (e.touches.length !== 1) return;
      var t = e.touches[0];
      var pos = normCoords(t.clientX, t.clientY);
      if (!pos) return;
      sendWs({ type: "mouse_move", x: pos.x, y: pos.y });
      showRipple(t.clientX, t.clientY);
      longPressed = false;

      if (dragMode) {
        isDragging = true;
        sendWs({ type: "mouse_btn", button: "left", action: "down" });
        return;
      }

      pressTimer = setTimeout(function () {
        longPressed = true;
        sendWs({ type: "mouse_btn", button: "right", action: "click" });
        if (navigator.vibrate) navigator.vibrate(30);
      }, 430);
    }, { passive: false });

    els.pcCanvas.addEventListener("touchmove", function (e) {
      e.preventDefault();
      if (e.touches.length === 2) {
        var avgY = (e.touches[0].clientY + e.touches[1].clientY) / 2;
        if (twoFingerLastY !== null) {
          var dy = avgY - twoFingerLastY;
          if (Math.abs(dy) > 3) {
            sendWs({ type: "mouse_wheel", dy: Math.round(dy * 2.5), dx: 0 });
            twoFingerLastY = avgY;
          }
        }
        return;
      }
      clearTimeout(pressTimer);
      if (e.touches.length === 1 && isDragging) {
        var pos = normCoords(e.touches[0].clientX, e.touches[0].clientY);
        if (pos) sendWs({ type: "mouse_move", x: pos.x, y: pos.y });
      }
    }, { passive: false });

    els.pcCanvas.addEventListener("touchend", function (e) {
      e.preventDefault();
      clearTimeout(pressTimer);
      twoFingerLastY = null;
      if (isDragging) {
        isDragging = false;
        sendWs({ type: "mouse_btn", button: "left", action: "up" });
        return;
      }
      if (longPressed || e.changedTouches.length === 0) return;
      var now = Date.now();
      if (now - lastTap < 270) {
        sendWs({ type: "mouse_btn", button: "left", action: "double" });
        lastTap = 0;
      } else {
        sendWs({ type: "mouse_btn", button: "left", action: "click" });
        lastTap = now;
      }
    }, { passive: false });
  })();

  // Precision Trackpad
  (function setupTrackpad() {
    var lastX = null;
    var lastY = null;
    var moved = false;
    var fingerCount = 0;
    var twoY = null;

    els.trackpadSurface.addEventListener("touchstart", function (e) {
      e.preventDefault();
      fingerCount = e.touches.length;
      moved = false;
      if (fingerCount === 1) {
        lastX = e.touches[0].clientX;
        lastY = e.touches[0].clientY;
      } else if (fingerCount === 2) {
        twoY = (e.touches[0].clientY + e.touches[1].clientY) / 2;
      }
    }, { passive: false });

    els.trackpadSurface.addEventListener("touchmove", function (e) {
      e.preventDefault();
      var sens = Number(els.tpSensitivity.value) || 2.2;
      if (e.touches.length === 1 && lastX !== null) {
        var dx = Math.round((e.touches[0].clientX - lastX) * sens);
        var dy = Math.round((e.touches[0].clientY - lastY) * sens);
        if (Math.abs(dx) > 0 || Math.abs(dy) > 0) {
          moved = true;
          sendWs({ type: "mouse_delta", dx: dx, dy: dy });
          lastX = e.touches[0].clientX;
          lastY = e.touches[0].clientY;
        }
      } else if (e.touches.length === 2 && twoY !== null) {
        var avg = (e.touches[0].clientY + e.touches[1].clientY) / 2;
        var sdy = Math.round((avg - twoY) * 2.8);
        if (Math.abs(sdy) > 4) {
          moved = true;
          sendWs({ type: "mouse_wheel", dy: sdy, dx: 0 });
          twoY = avg;
        }
      }
    }, { passive: false });

    els.trackpadSurface.addEventListener("touchend", function (e) {
      e.preventDefault();
      if (!moved && e.touches.length === 0) {
        if (fingerCount === 2) sendWs({ type: "mouse_btn", button: "right", action: "click" });
        else if (fingerCount === 1) sendWs({ type: "mouse_btn", button: "left", action: "click" });
      }
      if (e.touches.length === 0) {
        lastX = null; lastY = null; twoY = null; fingerCount = 0;
      }
    }, { passive: false });
  })();

  // Phone -> Laptop Mirror / Camera Streamer
  function checkHttpsWarning() {
    var secure = location.protocol === "https:" || location.hostname === "localhost" || location.hostname === "127.0.0.1";
    els.httpsWarnBox.style.display = secure ? "none" : "block";
  }

  function startCast(mode) {
    stopCast();
    if (!navigator.mediaDevices) {
      toast("Trình duyệt chặn media trên HTTP thường. Hãy bật HTTPS LAN trên Laptop!");
      checkHttpsWarning();
      return;
    }

    var promise = mode === "screen"
      ? (navigator.mediaDevices.getDisplayMedia ? navigator.mediaDevices.getDisplayMedia({ video: { frameRate: 24 }, audio: false }) : Promise.reject(new Error("Thiết bị không hỗ trợ chia sẻ màn hình web")))
      : navigator.mediaDevices.getUserMedia({ video: { facingMode: mode === "front" ? "user" : "environment", width: { ideal: 1280 }, height: { ideal: 720 } }, audio: false });

    promise.then(function (stream) {
      castStream = stream;
      els.castVideo.srcObject = stream;
      els.btnCastStop.style.display = "inline-block";
      els.castStatusText.textContent = "Đang truyền trực tiếp lên Laptop...";
      sendWs({ type: "phone_mirror_meta", active: true, source: mode });

      var c = els.castCanvas;
      var ctx = c.getContext("2d");
      castTimer = setInterval(function () {
        if (!ws || ws.readyState !== 1 || !els.castVideo.videoWidth) return;
        var vw = els.castVideo.videoWidth;
        var vh = els.castVideo.videoHeight;
        var maxW = 960;
        var w = vw > maxW ? maxW : vw;
        var h = Math.round(vh * (w / vw));
        if (c.width !== w || c.height !== h) { c.width = w; c.height = h; }
        ctx.drawImage(els.castVideo, 0, 0, w, h);
        c.toBlob(function (blob) {
          if (!blob || !ws || ws.readyState !== 1) return;
          blob.arrayBuffer().then(function (arrBuf) {
            var jpg = new Uint8Array(arrBuf);
            var pkt = new Uint8Array(9 + jpg.length);
            pkt[0] = 0x02;
            pkt[1] = w & 0xff; pkt[2] = (w >> 8) & 0xff;
            pkt[3] = h & 0xff; pkt[4] = (h >> 8) & 0xff;
            pkt.set(jpg, 9);
            ws.send(pkt);
          });
        }, "image/jpeg", 0.65);
      }, 66);

      stream.getVideoTracks()[0].onended = stopCast;
    }).catch(function (err) {
      toast("Không mở được luồng: " + (err && err.message ? err.message : err));
    });
  }

  function stopCast() {
    if (castTimer) { clearInterval(castTimer); castTimer = null; }
    if (castStream) {
      castStream.getTracks().forEach(function (t) { t.stop(); });
      castStream = null;
    }
    els.castVideo.srcObject = null;
    els.btnCastStop.style.display = "none";
    els.castStatusText.textContent = "Đã dừng phát luồng.";
    sendWs({ type: "phone_mirror_meta", active: false });
  }

  function refreshSharedFiles() {
    fetch("/api/files?pin=" + encodeURIComponent(pin))
      .then(function (r) { return r.json(); })
      .then(function (data) {
        var list = data.shared || [];
        if (!list.length) {
          els.mobileSharedList.innerHTML = '<div class="upload-status">Chưa có file nào được chia sẻ từ Laptop.</div>';
          return;
        }
        els.mobileSharedList.innerHTML = "";
        list.forEach(function (f) {
          var row = document.createElement("div");
          row.className = "m-file-row";
          row.innerHTML = "<span>" + f.Name + "</span>" +
            "<a class='m-btn m-btn-glass' href='/api/files/download?bucket=shared&name=" + encodeURIComponent(f.Name) + "&pin=" + encodeURIComponent(pin) + "'>Tải về</a>";
          els.mobileSharedList.appendChild(row);
        });
      });
  }

  // UI Event Wiring
  els.btnPinSubmit.onclick = function () { verifyPinAndConnect(els.pinInput.value.trim()); };

  document.querySelectorAll(".dock-btn").forEach(function (btn) {
    btn.onclick = function () {
      activeMode = btn.getAttribute("data-mode");
      document.querySelectorAll(".dock-btn").forEach(function (b) { b.classList.remove("active"); });
      document.querySelectorAll(".mode-view").forEach(function (v) { v.classList.remove("active"); });
      btn.classList.add("active");
      document.getElementById("view-" + activeMode).classList.add("active");
      sendWs({ type: "stream_pref", wantsStream: activeMode === "screen" });
      if (activeMode === "cast") checkHttpsWarning();
      if (activeMode === "files") refreshSharedFiles();
    };
  });

  els.btnHudCollapse.onclick = function () {
    hudCollapsed = true;
    els.hudTop.style.display = "none";
    els.bottomDock.style.display = "none";
    els.screenToolbar.style.display = "none";
    els.btnHudExpand.style.display = "block";
  };
  els.btnHudExpand.onclick = function () {
    hudCollapsed = false;
    els.hudTop.style.display = "flex";
    els.bottomDock.style.display = "grid";
    els.screenToolbar.style.display = "flex";
    els.btnHudExpand.style.display = "none";
  };

  els.btnToggleKeyboard.onclick = function () {
    els.kbdDrawer.style.display = els.kbdDrawer.style.display === "none" ? "flex" : "none";
  };
  els.btnDragMode.onclick = function () {
    dragMode = !dragMode;
    els.btnDragMode.classList.toggle("active", dragMode);
    els.btnDragMode.textContent = dragMode ? "✋ Kéo thả: BẬT" : "✋ Kéo thả: Tắt";
  };
  els.btnRightClickQuick.onclick = function () { sendWs({ type: "mouse_btn", button: "right", action: "click" }); };
  els.btnSwitchMonitor.onclick = function () {
    currentMonitor = (currentMonitor + 1) % Math.max(1, monitorCount);
    sendWs({ type: "stream_pref", monitorIndex: currentMonitor });
    toast("Đã chuyển sang màn hình #" + (currentMonitor + 1));
  };
  els.btnMobileFullscreen.onclick = function () {
    if (!document.fullscreenElement && document.documentElement.requestFullscreen) {
      document.documentElement.requestFullscreen();
    } else if (document.exitFullscreen) {
      document.exitFullscreen();
    }
  };

  els.btnSendText.onclick = function () {
    if (!els.remoteTextInput.value) return;
    sendWs({ type: "key_text", text: els.remoteTextInput.value });
    els.remoteTextInput.value = "";
  };
  els.btnTpSendText.onclick = function () {
    if (!els.tpTextInput.value) return;
    sendWs({ type: "key_text", text: els.tpTextInput.value });
    els.tpTextInput.value = "";
  };
  els.btnTpLeft.onclick = function () { sendWs({ type: "mouse_btn", button: "left", action: "click" }); };
  els.btnTpRight.onclick = function () { sendWs({ type: "mouse_btn", button: "right", action: "click" }); };

  document.querySelectorAll("[data-combo]").forEach(function (b) {
    b.onclick = function () { sendWs({ type: "key_combo", combo: b.getAttribute("data-combo") }); };
  });
  document.querySelectorAll("[data-macro]").forEach(function (b) {
    b.onclick = function () {
      sendWs({ type: "macro", action: b.getAttribute("data-macro") });
      if (navigator.vibrate) navigator.vibrate(15);
      toast("Đã thực thi!");
    };
  });

  els.btnCastScreen.onclick = function () { startCast("screen"); };
  els.btnCastCamBack.onclick = function () { startCast("back"); };
  els.btnCastCamFront.onclick = function () { startCast("front"); };
  els.btnCastStop.onclick = stopCast;

  els.mobileUploadInput.onchange = function () {
    var files = els.mobileUploadInput.files;
    if (!files || !files.length) return;
    els.uploadStatus.textContent = "Đang gửi " + files.length + " file...";
    var done = 0;
    Array.prototype.forEach.call(files, function (f) {
      fetch("/api/files/upload?bucket=received&name=" + encodeURIComponent(f.name) + "&pin=" + encodeURIComponent(pin), {
        method: "POST",
        body: f
      }).then(function () {
        done++;
        els.uploadStatus.textContent = "Đã gửi " + done + "/" + files.length + " file lên Laptop!";
        if (done === files.length) toast("Gửi file hoàn tất!");
      });
    });
  };

  els.btnMobilePushClip.onclick = function () {
    sendWs({ type: "clipboard_push", text: els.mobileClipText.value });
    toast("Đã gửi Clipboard lên Laptop!");
  };
  els.btnMobileCopyClip.onclick = function () {
    if (navigator.clipboard) navigator.clipboard.writeText(els.mobileClipText.value);
    toast("Đã copy vào điện thoại!");
  };

  verifyPinAndConnect(pin);
})();
