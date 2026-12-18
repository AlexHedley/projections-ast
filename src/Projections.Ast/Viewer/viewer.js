(() => {
  "use strict";
  const themeKey = "ast-projections-theme";
  const themeToggle = document.getElementById("theme-toggle");
  const storedTheme = (() => {
    try { return localStorage.getItem(themeKey); } catch (_) { return null; }
  })();
  const initialTheme = storedTheme === "dark" || storedTheme === "light" ? storedTheme :
    (window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");
  const setTheme = (theme, persist = true) => {
    document.documentElement.dataset.theme = theme;
    if (persist) {
      try { localStorage.setItem(themeKey, theme); } catch (_) {}
    }
    if (themeToggle) {
      const dark = theme === "dark";
      themeToggle.setAttribute("aria-pressed", String(dark));
      themeToggle.setAttribute("aria-label", dark ? "Switch to light mode" : "Switch to dark mode");
      themeToggle.title = dark ? "Switch to light mode" : "Switch to dark mode";
      themeToggle.querySelector(".theme-icon").textContent = dark ? "☀" : "◐";
      themeToggle.querySelector(".theme-label").textContent = dark ? "Light" : "Dark";
    }
  };
  setTheme(initialTheme, false);
  themeToggle?.addEventListener("click", () => {
    setTheme(document.documentElement.dataset.theme === "dark" ? "light" : "dark");
  });
  const data = JSON.parse(document.getElementById("comparison-data").textContent);
  const canvas = document.getElementById("canvas");
  const modes = [...document.querySelectorAll(".mode")];
  const controls = document.getElementById("animation-controls");
  const swipeControls = document.getElementById("swipe-controls");
  const timeline = document.getElementById("timeline");
  const stepLabel = document.getElementById("step-label");
  const stepDescription = document.getElementById("step-description");
  const play = document.getElementById("play");
  const back = document.getElementById("back");
  const next = document.getElementById("next");
  const swipe = document.getElementById("swipe-range");
  const labels = {
    diff: ["Unified diff", "All changes in one view"],
    side: ["Side by side", "Compare each revision"],
    animated: ["Animated", "Step through each finding"],
    swipe: ["Swipe", "Reveal the before and after"]
  };
  const byPath = files => new Map(files.map(file => [file.path, file]));
  const oldFiles = byPath(data.before.files);
  const newFiles = byPath(data.after.files);
  const paths = [...new Set([...oldFiles.keys(), ...newFiles.keys()])].sort();
  const changes = data.review.findings;
  const fileFindings = new Map();
  const declarationFindings = new Map();
  changes.forEach((finding, index) => {
    if (finding.kind === "file-changed") fileFindings.set(finding.path, { ...finding, step: index + 1 });
    else {
      if (!declarationFindings.has(finding.path)) declarationFindings.set(finding.path, new Map());
      declarationFindings.get(finding.path).set(finding.subject, { ...finding, step: index + 1 });
    }
  });
  const groups = paths.map(path => {
    const before = oldFiles.get(path);
    const after = newFiles.get(path);
    const oldDeclarations = new Map((before?.declarations ?? []).map(item => [item.id, item]));
    const newDeclarations = new Map((after?.declarations ?? []).map(item => [item.id, item]));
    return {
      path, before, after, finding: fileFindings.get(path),
      rows: [...new Set([...oldDeclarations.keys(), ...newDeclarations.keys()])].sort().map(id => ({
        id, before: oldDeclarations.get(id), after: newDeclarations.get(id),
        finding: declarationFindings.get(path)?.get(id)
      }))
    };
  });
  let mode = "diff";
  let step = 0;
  let timer = null;
  const node = (tag, className, value) => {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (value !== undefined) element.textContent = value;
    return element;
  };
  const append = (parent, ...children) => {
    children.forEach(child => parent.append(child));
    return parent;
  };
  const status = finding => {
    if (!finding) return "unchanged";
    if (finding.kind === "added") return "added";
    if (finding.kind === "removed") return "removed";
    return "changed";
  };
  const statusLabel = finding => {
    if (!finding) return "Unchanged";
    if (finding.level === "contract-risk") return finding.kind === "added" ? "Added · risk" :
      finding.kind === "removed" ? "Removed · risk" : "Contract risk";
    if (finding.kind === "implementation-changed") return "Implementation";
    return finding.kind === "added" ? "Added" : finding.kind === "removed" ? "Removed" : "Changed";
  };
  const shortKind = kind => kind.replace(/Declaration$/, "").replace(/Member$/, "");
  const signature = (value, css, prefix) => {
    const row = node("div", `signature ${css || ""}`);
    row.title = value;
    if (prefix) row.append(node("span", "signature-label", prefix));
    row.append(document.createTextNode(value));
    return row;
  };
  function card(row, side, finding, diff) {
    const oldValue = row.before;
    const newValue = row.after;
    const value = side === "before" ? oldValue : newValue;
    if (!value) return node("div", "card placeholder", side === "before" ? "Not present before" : "Not present after");
    const change = status(finding);
    const element = node("article", `card ${change}`);
    element.dataset.subject = row.id;
    element.dataset.status = change;
    element.dataset.side = side;
    if (finding) element.title = finding.message;
    const kind = shortKind(value.kind);
    const header = node("div", "card-top");
    const title = node("span", "card-name", row.id);
    title.title = row.id;
    append(header, node("span", "kind-icon", kind.charAt(0)), title,
      node("span", "tag", statusLabel(finding)));
    element.append(header);
    if (diff && oldValue && newValue && oldValue.signature !== newValue.signature) {
      append(element, signature(oldValue.signature, "before-value", "− BEFORE"),
        signature(newValue.signature, "after-value", "+ AFTER"));
    } else {
      element.append(signature(value.signature));
      if (finding?.kind === "implementation-changed")
        element.append(node("div", "detail", "Implementation changed · body not stored in snapshot"));
      else if (finding)
        element.append(node("div", "detail", finding.message));
    }
    element.append(node("div", "detail", `${kind} · line ${value.line} · ${value.externallyVisible ? "externally visible" : "non-public"}`));
    return element;
  }
  function fileHeader(group, side, activeFinding) {
    const file = group[side];
    const head = node("div", "file-heading");
    const path = node("span", "path", group.path);
    path.title = group.path;
    const label = !file ? "Not present" : activeFinding ? "File changed" : "Source file";
    const detail = node("span", "file-status", label);
    if (activeFinding) detail.title = activeFinding.message;
    return append(head, path, detail);
  }
  function fileNote(group, finding) {
    const text = finding ? finding.message : "File-level changes include imports, directives, top-level code and order.";
    const note = node("div", "file-note", text);
    note.title = text;
    return note;
  }
  function pane(side, style) {
    const column = node("div", "column");
    column.setAttribute("role", "group");
    column.setAttribute("aria-label", side === "before" ? "Before revision" : "After revision");
    const title = node("div", "column-title");
    append(title, node("strong", null, side === "before" ? "BEFORE" : "AFTER"),
      node("span", null, side === "before" ? "Base revision" : "Head revision"));
    column.append(title);
    if (!groups.length) column.append(node("div", "empty", "No C# files in either snapshot."));
    for (const group of groups) {
      const wrapper = node("section", "file-group");
      wrapper.append(fileHeader(group, side, group.finding));
      wrapper.append(fileNote(group, group.finding));
      const cards = node("div", "cards");
      if (!group.rows.length) cards.append(node("div", "card placeholder", group[side] ? "No declarations" : "File not present"));
      for (const row of group.rows) {
        let visibleFinding = row.finding;
        if (style === "held" && ((side === "before" && !row.before) || (side === "after" && !row.after)))
          visibleFinding = null;
        cards.append(card(row, side, visibleFinding, false));
      }
      wrapper.append(cards);
      column.append(wrapper);
    }
    return column;
  }
  function diffView() {
    const container = node("div", "diff-view");
    if (!groups.length) container.append(node("div", "empty", "No C# files in either snapshot."));
    for (const group of groups) {
      const wrapper = node("section", "file-group");
      wrapper.append(fileHeader(group, group.after ? "after" : "before", group.finding));
      wrapper.append(fileNote(group, group.finding));
      const cards = node("div", "cards");
      if (!group.rows.length) cards.append(node("div", "card placeholder", "No extracted declarations"));
      for (const row of group.rows) cards.append(card(row, row.after ? "after" : "before", row.finding, true));
      wrapper.append(cards);
      container.append(wrapper);
    }
    return container;
  }
  function animationView() {
    const container = node("div", "animated-canvas");
    if (!groups.length) container.append(node("div", "empty", "No C# files in either snapshot."));
    for (const group of groups) {
      const wrapper = node("section", "file-group");
      const fileSide = group.finding && step >= group.finding.step ? "after" : "before";
      const activeFile = group.finding?.step === step && step < changes.length ? group.finding : null;
      wrapper.append(fileHeader(group, fileSide, activeFile));
      wrapper.append(fileNote(group, group.finding && step >= group.finding.step ? group.finding : null));
      const cards = node("div", "cards");
      if (!group.rows.length) cards.append(node("div", "card placeholder", "No extracted declarations"));
      for (const row of group.rows) {
        const side = row.finding && step >= row.finding.step ? "after" : "before";
        const active = row.finding?.step === step && step < changes.length ? row.finding : null;
        cards.append(card(row, side, active, false));
      }
      wrapper.append(cards);
      container.append(wrapper);
    }
    return container;
  }
  function updateStep() {
    timeline.value = String(step);
    stepLabel.textContent = `${step} / ${changes.length}`;
    stepDescription.textContent = step === 0 ? "Before: no changes applied." :
      `${step === changes.length ? "After: all changes applied. " : ""}` +
      `${changes[step - 1].path} · ${changes[step - 1].subject}: ${changes[step - 1].message}`;
    timeline.setAttribute("aria-valuetext", step === 0 ? "Before" :
      step === changes.length ? "After" : `Step ${step} of ${changes.length}: ${changes[step - 1].message}`);
    back.disabled = step === 0;
    next.disabled = step === changes.length;
  }
  function stop() {
    if (timer !== null) clearInterval(timer);
    timer = null;
    play.textContent = "▶ Play";
    play.setAttribute("aria-label", "Play animation");
  }
  function render() {
    canvas.replaceChildren();
    if (mode === "diff") canvas.append(diffView());
    if (mode === "side") canvas.append(append(node("div", "columns"), pane("before", "held"), pane("after", "held")));
    if (mode === "animated") {
      canvas.append(animationView());
      updateStep();
    }
    if (mode === "swipe") {
      const stage = node("div", "swipe-stage");
      stage.style.setProperty("--swipe", `${swipe.value}%`);
      stage.append(pane("before", "held"));
      const overlay = node("div", "swipe-after");
      overlay.append(pane("after", "held"));
      append(stage, overlay, node("div", "swipe-line"));
      canvas.append(stage);
    }
  }
  function setMode(value) {
    stop();
    mode = value;
    modes.forEach(button => {
      const active = button.dataset.mode === mode;
      button.classList.toggle("active", active);
      button.setAttribute("aria-pressed", String(active));
    });
    controls.hidden = mode !== "animated";
    stepDescription.hidden = mode !== "animated";
    swipeControls.hidden = mode !== "swipe";
    document.getElementById("view-title").textContent = labels[mode][0];
    document.getElementById("view-description").textContent = labels[mode][1];
    render();
  }
  for (const level of ["risk", "review", "info"]) {
    const name = level === "risk" ? "contract-risk" : level;
    document.getElementById(`${level}-count`).textContent = changes.filter(f => f.level === name).length;
  }
  timeline.max = String(changes.length);
  timeline.disabled = changes.length === 0;
  play.disabled = changes.length === 0;
  modes.forEach(button => button.addEventListener("click", () => setMode(button.dataset.mode)));
  back.addEventListener("click", () => { stop(); step = Math.max(0, step - 1); render(); });
  next.addEventListener("click", () => { stop(); step = Math.min(changes.length, step + 1); render(); });
  timeline.addEventListener("input", () => { stop(); step = Number(timeline.value); render(); });
  play.addEventListener("click", () => {
    if (timer !== null) { stop(); return; }
    if (step === changes.length) step = 0;
    render();
    play.textContent = "Ⅱ Pause";
    play.setAttribute("aria-label", "Pause animation");
    timer = setInterval(() => {
      step = Math.min(changes.length, step + 1);
      render();
      if (step === changes.length) stop();
    }, 900);
  });
  swipe.addEventListener("input", () => {
    document.getElementById("swipe-label").textContent = `${swipe.value}%`;
    swipe.setAttribute("aria-valuetext", `${swipe.value}% before, ${100 - Number(swipe.value)}% after`);
    canvas.querySelector(".swipe-stage")?.style.setProperty("--swipe", `${swipe.value}%`);
  });
  swipe.dispatchEvent(new Event("input"));
  setMode("diff");
})();
