export function downloadTextFile(fileName, content, mimeType) {
    const blob = new Blob([content], { type: mimeType || "application/json;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName || "report.json";
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export function pickTextFile(accept) {
    return new Promise((resolve) => {
        const input = document.createElement("input");
        input.type = "file";
        input.accept = accept || ".json,application/json";
        input.style.display = "none";
        let settled = false;

        const finish = (value) => {
            if (settled) return;
            settled = true;
            input.remove();
            resolve(value);
        };

        input.addEventListener("change", async () => {
            const file = input.files && input.files[0];
            if (!file) {
                finish(null);
                return;
            }
            try {
                const text = await file.text();
                finish(JSON.stringify({ name: file.name, content: text }));
            } catch {
                finish(null);
            }
        });

        input.addEventListener("cancel", () => finish(null));
        document.body.appendChild(input);
        input.click();
    });
}
