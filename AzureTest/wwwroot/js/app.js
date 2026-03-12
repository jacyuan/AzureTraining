function setStatus(elementId, message, isError) {
    const el = document.getElementById(elementId);
    el.textContent = message;
    el.className = 'status ' + (isError ? 'error' : 'success');
}

function createCell(text) {
    const td = document.createElement('td');
    td.textContent = text;
    return td;
}

// --- Blob Storage ---

async function listBlobs() {
    try {
        const res = await fetch('/api/blob');
        if (!res.ok) throw new Error(await res.text());
        const blobs = await res.json();

        const tbody = document.querySelector('#blobTable tbody');
        tbody.replaceChildren();

        if (blobs.length === 0) {
            setStatus('blobStatus', 'No files found in container.', false);
            return;
        }

        blobs.forEach(b => {
            const tr = document.createElement('tr');
            const size = b.contentLength != null ? (b.contentLength / 1024).toFixed(1) + ' KB' : '-';
            const modified = b.lastModified ? new Date(b.lastModified).toLocaleString() : '-';

            tr.appendChild(createCell(b.name));
            tr.appendChild(createCell(size));
            tr.appendChild(createCell(modified));

            const actionTd = document.createElement('td');
            const link = document.createElement('a');
            link.href = '/api/blob/download/' + encodeURIComponent(b.name);
            link.textContent = 'Download';
            actionTd.appendChild(link);
            tr.appendChild(actionTd);

            tbody.appendChild(tr);
        });
        setStatus('blobStatus', `Found ${blobs.length} file(s).`, false);
    } catch (err) {
        setStatus('blobStatus', 'Error: ' + err.message, true);
    }
}

async function uploadBlob() {
    const input = document.getElementById('fileInput');
    if (!input.files.length) {
        setStatus('blobStatus', 'Please select a file first.', true);
        return;
    }

    const formData = new FormData();
    formData.append('file', input.files[0]);

    try {
        const res = await fetch('/api/blob/upload', { method: 'POST', body: formData });
        if (!res.ok) throw new Error(await res.text());
        const result = await res.json();
        setStatus('blobStatus', 'Uploaded: ' + result.name, false);
        input.value = '';
        await listBlobs();
    } catch (err) {
        setStatus('blobStatus', 'Error: ' + err.message, true);
    }
}

// --- Service Bus ---

async function sendMessage() {
    const input = document.getElementById('messageInput');
    const body = input.value.trim();
    if (!body) {
        setStatus('busStatus', 'Please enter a message.', true);
        return;
    }

    try {
        const res = await fetch('/api/servicebus/send', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ body })
        });
        if (!res.ok) throw new Error(await res.text());
        setStatus('busStatus', 'Message sent!', false);
        input.value = '';
    } catch (err) {
        setStatus('busStatus', 'Error: ' + err.message, true);
    }
}

async function receiveMessages() {
    try {
        const res = await fetch('/api/servicebus/receive?maxMessages=10');
        if (!res.ok) throw new Error(await res.text());
        const messages = await res.json();

        const list = document.getElementById('messageList');
        list.replaceChildren();

        if (messages.length === 0) {
            setStatus('busStatus', 'No messages in queue.', false);
            return;
        }

        messages.forEach(m => {
            const li = document.createElement('li');
            const strong = document.createElement('strong');
            strong.textContent = m.body;
            li.appendChild(strong);

            const meta = document.createElement('span');
            meta.className = 'meta';
            const time = m.enqueuedTime ? new Date(m.enqueuedTime).toLocaleString() : '';
            meta.textContent = ' ' + (m.messageId ?? '') + ' ' + time;
            li.appendChild(meta);

            list.appendChild(li);
        });
        setStatus('busStatus', `Received ${messages.length} message(s).`, false);
    } catch (err) {
        setStatus('busStatus', 'Error: ' + err.message, true);
    }
}
