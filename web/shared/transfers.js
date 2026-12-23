window.TransferQueue = {
  formatBytes: function (n) {
    if (n < 1024) return n + " B";
    if (n < 1048576) return (n / 1024).toFixed(1) + " KB";
    return (n / 1048576).toFixed(2) + " MB";
  },

  create: function (root, upload, onSuccess) {
    const items = [];
    let active;
    root.classList.add("transfer-queue");
    const summary = document.createElement("strong");
    summary.setAttribute("role", "status");
    const controls = document.createElement("div");
    const list = document.createElement("ul");
    const retry = document.createElement("button");
    const clear = document.createElement("button");
    retry.type = clear.type = "button";
    retry.textContent = "Thử lại tệp lỗi";
    clear.textContent = "Xóa lịch sử";
    controls.append(retry, clear);

    function updateSummary() {
      if (!items.length) return root.replaceChildren();
      if (!root.contains(list)) root.replaceChildren(summary, controls, list);
      const done = items.filter(item => item.state === "done").length;
      const failed = items.filter(item => item.state === "failed");
      const canceled = items.filter(item => item.state === "canceled").length;
      let text = done + "/" + items.length + " tệp đã gửi";
      if (failed.length) {
        const missing = failed.length === 1 ? failed[0].file.name : failed.length + " tệp";
        text += " · " + missing + " chưa gửi được";
      }
      if (canceled) text += " · " + canceled + " đã hủy";
      summary.textContent = text;
      retry.hidden = !failed.length;
      clear.hidden = !(done || canceled || failed.length);
    }

    function setState(item, state, message) {
      item.state = state;
      item.status.textContent = message;
      item.row.dataset.state = state;
      item.bar.hidden = state !== "sending";
      item.action.hidden = state === "done";
      const label = state === "failed" ? "Thử lại" : state === "canceled" ? "Gửi tiếp" : "Hủy gửi";
      item.action.textContent = label;
      item.action.setAttribute("aria-label", label + " " + item.name.textContent);
    }

    function queue(item) {
      item.bar.value = 0;
      setState(item, "waiting", "Đang chờ");
    }

    async function run() {
      if (active) return;
      const item = items.find(entry => entry.state === "waiting");
      if (!item) return;
      active = new AbortController();
      const signal = active.signal;
      const file = item.file;
      setState(item, "sending", "Đang gửi…");
      let result;
      try {
        result = await upload(file, (sent, total) => {
          if (signal.aborted) return;
          item.bar.value = total ? sent / total : 1;
          const size = window.TransferQueue.formatBytes;
          item.status.textContent = "Đang gửi " + Math.round(item.bar.value * 100) + "% · " + size(sent) + " / " + size(total);
        }, signal);
        if (signal.aborted) return;
        if (!result || !result.ok) throw new Error(result?.error || "Chưa xác nhận lưu tệp");
        const renamed = result.name && result.name !== file.name;
        setState(item, "done", renamed ? "Đã lưu thành " + result.name : "Đã gửi");
        item.file = null;
      } catch (err) {
        if (!signal.aborted) setState(item, "failed", "Thất bại · " + (err?.message || String(err)));
        return;
      } finally {
        active = null;
        updateSummary();
        run();
      }
      if (onSuccess) onSuccess(result, file);
    }

    function enqueue(files) {
      for (const file of files) {
        const row = document.createElement("li");
        row.innerHTML = "<div><bdi></bdi><span></span><progress></progress></div><button type='button'></button>";
        const item = {
          file, row, name: row.querySelector("bdi"), status: row.querySelector("span"),
          bar: row.querySelector("progress"), action: row.querySelector("button")
        };
        item.name.textContent = file.name;
        item.bar.setAttribute("aria-label", "Tiến độ gửi " + file.name);
        item.action.onclick = () => {
          if (item.state === "sending" || item.state === "waiting") {
            if (item.state === "sending") active.abort();
            setState(item, "canceled", "Đã hủy");
          } else {
            queue(item);
          }
          updateSummary();
          run();
        };
        queue(item);
        items.push(item);
        list.append(row);
      }
      updateSummary();
      run();
    }

    retry.onclick = () => {
      for (const item of items) if (item.state === "failed") queue(item);
      updateSummary();
      run();
    };
    clear.onclick = () => {
      for (let i = items.length - 1; i >= 0; i--) {
        if (items[i].state === "waiting" || items[i].state === "sending") continue;
        items[i].row.remove();
        items.splice(i, 1);
      }
      updateSummary();
    };
    enqueue.clear = () => {
      if (active) active.abort();
      items.length = 0;
      list.replaceChildren();
      updateSummary();
    };
    return enqueue;
  }
};
