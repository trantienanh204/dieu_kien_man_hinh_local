(() => {
  const byId = id => document.getElementById(id);
  const pairing = byId("pairing");
  const modal = byId("qrModal");
  const hint = byId("httpsHintText");
  const defaultHint = hint.textContent;
  const android = byId("androidControl");
  const privacy = byId("privacyChoices");
  const replay = byId("allowReplay");
  const photos = byId("allowPhotos");
  const tab = name => document.querySelector('[data-tab="' + name + '"]');
  const qr = mode => document.querySelector('[data-qrmode="' + mode + '"]');
  let paired, editing = false;

  function setAdvanced(advanced) {
    document.body.classList.toggle("show-advanced", advanced);
    byId("advancedMode").setAttribute("aria-pressed", advanced);
    byId("basicMode").setAttribute("aria-pressed", !advanced);
    if (!advanced) {
      if (document.querySelector(".tab-btn.advanced.active")) tab("mirror").click();
      if (document.querySelector("#qrModeRow .advanced.active")) qr("control").click();
      android.open = false;
    }
  }
  byId("advancedMode").onclick = () => setAdvanced(true);
  byId("basicMode").onclick = () => setAdvanced(false);
  byId("qrModeRow").addEventListener("click", () => { hint.textContent = defaultHint; });
  document.querySelector(".tabs").addEventListener("click", event => {
    const active = event.target.closest(".tab-btn");
    if (!active) return;
    document.querySelector(".tab-btn[aria-current]")?.removeAttribute("aria-current");
    active.setAttribute("aria-current", "page");
  });
  qr("usb").addEventListener("click", () => {
    tab("mirror").click();
    android.open = true;
    byId("tab-mirror").scrollTop = 0;
  });

  function showPairing() {
    pairing.open = true;
    pairing.scrollIntoView({ block: "start" });
  }
  byId("viewLaptop").onclick = () => {
    qr("view").click();
    hint.textContent = "Quét QR để xem. Muốn dùng chuột và bàn phím, chọn Điều khiển.";
    showPairing();
  };
  byId("castPhone").onclick = () => {
    qr("control").click();
    hint.textContent = "Bật HTTPS LAN, quét QR rồi chọn Chiếu ĐT trên điện thoại.";
    showPairing();
  };
  byId("sendFiles").onclick = () => {
    if (!paired) {
      qr("control").click();
      showPairing();
    }
    tab("files").click();
    byId("sharedDropzone").focus();
  };

  byId("closeQr").onclick = () => modal.close();
  modal.onclick = event => { if (event.target === modal) modal.close(); };
  modal.onkeydown = event => {
    if (event.key === "Tab") event.preventDefault(); // Only the close button is interactive.
  };
  modal.onclose = () => {
    if (document.activeElement !== document.body) return;
    (pairing.open && !byId("qrContainer").hidden ? byId("qrContainer") : pairing.querySelector("summary")).focus();
  };

  privacy.onchange = () => { editing = true; };
  byId("savePrivacyChoice").onclick = () => {
    const save = byId("savePrivacyChoice");
    save.disabled = replay.disabled = photos.disabled = true;
    window.savePrivacy(replay.checked, photos.checked, ok => {
      save.disabled = replay.disabled = photos.disabled = false;
      if (ok) editing = privacy.open = false;
    });
  };

  function sync(s) {
    if (s.clients) {
      const connected = s.clients.some(c => c.role === "mobile");
      if (connected !== paired) {
        paired = connected;
        pairing.open = !connected;
        if (connected && modal.open) modal.close();
      }
    }
    const enabled = s.appSettings?.ReplayEnabled ?? s.replay?.enabled;
    document.body.classList.toggle("replay-enabled", !!(enabled || s.replay?.privacyPaused));
    if (privacy.hidden && typeof s.privacyConfigured === "boolean") {
      privacy.hidden = false;
      privacy.open = !s.privacyConfigured;
    }
    if (!editing) {
      if (typeof enabled === "boolean") replay.checked = enabled;
      if (typeof s.autoPhotoClip === "boolean") photos.checked = s.autoPhotoClip;
    }
    const activity = byId("privacyActivity");
    const labels = [];
    if (enabled && !s.replay?.privacyPaused) labels.push(s.replay?.bufferedFrames ? "Đang đệm Replay" : "Replay bật");
    if (s.autoPhotoClip) labels.push("Đồng bộ ảnh bật");
    activity.textContent = labels.join(" · ");
    activity.hidden = !labels.length;
  }

  window.NexLayout = { sync, showPairing, openQr: () => modal.showModal() };
})();
