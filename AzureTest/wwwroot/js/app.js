let playerName = '';
let eventSource = null;
let totalQuestions = 0;

// --- Screen Management ---

function showScreen(screenId) {
    document.querySelectorAll('section').forEach(s => s.classList.add('hidden'));
    document.getElementById(screenId).classList.remove('hidden');
}

function setStatus(elementId, message, isError) {
    const el = document.getElementById(elementId);
    el.textContent = message;
    el.className = 'status ' + (isError ? 'error' : 'success');
}

// --- Join ---

document.getElementById('joinBtn').addEventListener('click', joinGame);
document.getElementById('playerNameInput').addEventListener('keydown', e => {
    if (e.key === 'Enter') joinGame();
});

async function joinGame() {
    const input = document.getElementById('playerNameInput');
    playerName = input.value.trim();
    if (!playerName) {
        setStatus('joinStatus', 'Please enter your name.', true);
        return;
    }

    try {
        const res = await fetch('/api/game/join', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ playerName })
        });

        if (!res.ok) {
            const text = await res.text();
            throw new Error(text);
        }

        connectSSE();
        showScreen('lobby-screen');
        loadPlayers();
    } catch (err) {
        setStatus('joinStatus', err.message, true);
    }
}

// --- SSE Connection ---

function connectSSE() {
    eventSource = new EventSource('/api/game/events?playerName=' + encodeURIComponent(playerName));

    eventSource.addEventListener('PlayerJoined', e => {
        const data = JSON.parse(e.data);
        renderPlayers(data.allPlayers);
    });

    eventSource.addEventListener('GameStarted', e => {
        const data = JSON.parse(e.data);
        totalQuestions = data.totalQuestions;
        showScreen('question-screen');
        document.getElementById('questionText').textContent = 'Get ready! First question in 10 seconds...';
        document.getElementById('questionCounter').textContent = data.quizTitle;
        startCountdown(10);
    });

    eventSource.addEventListener('QuestionSent', e => {
        const data = JSON.parse(e.data);
        renderQuestion(data);
    });

    eventSource.addEventListener('QuestionAnswered', e => {
        const data = JSON.parse(e.data);
        setStatus('questionStatus', data.playerName + ' answered!', false);
    });

    eventSource.addEventListener('AllAnswered', () => {
        document.getElementById('waitingMessage').textContent = 'All answered! Next question coming...';
    });

    eventSource.addEventListener('GameEnded', () => {
        showScreen('results-screen');
        if (eventSource) eventSource.close();
    });

    eventSource.onerror = () => {
        console.log('SSE connection error, will auto-reconnect...');
    };
}

// --- Lobby ---

document.getElementById('startBtn').addEventListener('click', startGame);

async function loadPlayers() {
    try {
        const res = await fetch('/api/game/players');
        const players = await res.json();
        renderPlayers(players.map(p => p.name));
    } catch (err) {
        console.error('Failed to load players', err);
    }
}

function renderPlayers(names) {
    const container = document.getElementById('playerList');
    container.replaceChildren();
    names.forEach(name => {
        const tag = document.createElement('span');
        tag.className = 'player-tag';
        tag.textContent = name;
        container.appendChild(tag);
    });
}

async function startGame() {
    try {
        const res = await fetch('/api/game/start', { method: 'POST' });
        if (!res.ok) {
            const text = await res.text();
            throw new Error(text);
        }
    } catch (err) {
        setStatus('lobbyStatus', err.message, true);
    }
}

// --- Question ---

function renderQuestion(data) {
    document.getElementById('questionCounter').textContent =
        'Question ' + (data.questionIndex + 1) + ' / ' + totalQuestions;
    document.getElementById('questionText').textContent = data.questionText;
    document.getElementById('waitingMessage').classList.add('hidden');
    document.getElementById('waitingMessage').textContent = 'Waiting for other players...';

    const statusEl = document.getElementById('questionStatus');
    statusEl.className = 'status';
    statusEl.style.display = 'none';

    const container = document.getElementById('answersContainer');
    container.replaceChildren();

    data.answers.forEach((answer, index) => {
        const btn = document.createElement('button');
        btn.className = 'answer-btn';
        btn.textContent = answer;
        btn.addEventListener('click', () => submitAnswer(data.questionIndex, index, btn));
        container.appendChild(btn);
    });
}

async function submitAnswer(questionIndex, answerIndex, selectedBtn) {
    const buttons = document.querySelectorAll('.answer-btn');
    buttons.forEach(b => { b.disabled = true; });
    selectedBtn.classList.add('selected');
    document.getElementById('waitingMessage').classList.remove('hidden');

    try {
        const res = await fetch('/api/game/answer', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ playerName, questionIndex, answerIndex })
        });
        if (!res.ok) throw new Error(await res.text());
    } catch (err) {
        setStatus('questionStatus', err.message, true);
    }
}

// --- Countdown ---

function startCountdown(seconds) {
    const el = document.getElementById('countdown');
    let remaining = seconds;
    el.textContent = remaining + 's';

    const interval = setInterval(() => {
        remaining--;
        if (remaining <= 0) {
            clearInterval(interval);
            el.textContent = '';
        } else {
            el.textContent = remaining + 's';
        }
    }, 1000);
}
