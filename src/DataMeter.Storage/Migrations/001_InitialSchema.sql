CREATE TABLE IF NOT EXISTS sessions (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    started_at_utc TEXT NOT NULL,
    ended_at_utc TEXT,
    active_seconds INTEGER NOT NULL DEFAULT 0,
    adapter_mode TEXT NOT NULL,
    adapter_id TEXT,
    adapter_name TEXT NOT NULL,
    adapter_kind TEXT NOT NULL,
    was_metered INTEGER NOT NULL DEFAULT 0,
    total_rx_bytes INTEGER NOT NULL DEFAULT 0,
    total_tx_bytes INTEGER NOT NULL DEFAULT 0,
    status TEXT NOT NULL,
    note TEXT NOT NULL DEFAULT ''
);

CREATE TABLE IF NOT EXISTS session_apps (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    session_id INTEGER NOT NULL,
    app_key TEXT NOT NULL,
    display_name TEXT NOT NULL,
    exe_path TEXT NOT NULL DEFAULT '',
    is_service INTEGER NOT NULL DEFAULT 0,
    service_names TEXT,
    rx_bytes INTEGER NOT NULL DEFAULT 0,
    tx_bytes INTEGER NOT NULL DEFAULT 0,
    peak_rx_bps INTEGER NOT NULL DEFAULT 0,
    peak_tx_bps INTEGER NOT NULL DEFAULT 0,
    tcp_rx_bytes INTEGER NOT NULL DEFAULT 0,
    tcp_tx_bytes INTEGER NOT NULL DEFAULT 0,
    udp_rx_bytes INTEGER NOT NULL DEFAULT 0,
    udp_tx_bytes INTEGER NOT NULL DEFAULT 0,
    foreground_bytes INTEGER NOT NULL DEFAULT 0,
    background_bytes INTEGER NOT NULL DEFAULT 0,
    first_seen_sec INTEGER NOT NULL DEFAULT 0,
    last_seen_sec INTEGER NOT NULL DEFAULT 0,
    exited INTEGER NOT NULL DEFAULT 0,
    UNIQUE(session_id, app_key),
    FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS session_timeline (
    session_id INTEGER NOT NULL,
    second_offset INTEGER NOT NULL,
    rx_bytes INTEGER NOT NULL DEFAULT 0,
    tx_bytes INTEGER NOT NULL DEFAULT 0,
    top_app_key TEXT,
    foreground_app_key TEXT,
    foreground_title TEXT,
    PRIMARY KEY (session_id, second_offset),
    FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS session_app_samples (
    session_id INTEGER NOT NULL,
    second_offset INTEGER NOT NULL,
    app_key TEXT NOT NULL,
    rx_bytes INTEGER NOT NULL DEFAULT 0,
    tx_bytes INTEGER NOT NULL DEFAULT 0,
    udp_bytes INTEGER NOT NULL DEFAULT 0,
    tcp_bytes INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (session_id, second_offset, app_key),
    FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS session_app_domains (
    session_id INTEGER NOT NULL,
    app_key TEXT NOT NULL,
    domain TEXT NOT NULL,
    rx_bytes INTEGER NOT NULL DEFAULT 0,
    tx_bytes INTEGER NOT NULL DEFAULT 0,
    hit_count INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (session_id, app_key, domain),
    FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS session_actions (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    session_id INTEGER NOT NULL,
    app_key TEXT NOT NULL,
    display_name TEXT NOT NULL,
    category TEXT NOT NULL,
    summary_label TEXT NOT NULL,
    window_context TEXT,
    top_domains TEXT NOT NULL DEFAULT '[]',
    start_sec INTEGER NOT NULL,
    end_sec INTEGER NOT NULL,
    rx_bytes INTEGER NOT NULL DEFAULT 0,
    tx_bytes INTEGER NOT NULL DEFAULT 0,
    avg_bps INTEGER NOT NULL DEFAULT 0,
    peak_bps INTEGER NOT NULL DEFAULT 0,
    udp_ratio REAL NOT NULL DEFAULT 0,
    foreground_ratio REAL NOT NULL DEFAULT 0,
    confidence TEXT NOT NULL,
    FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS session_alerts (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    session_id INTEGER NOT NULL,
    second_offset INTEGER NOT NULL,
    rule_type TEXT NOT NULL,
    app_key TEXT,
    message TEXT NOT NULL,
    trigger_bytes INTEGER NOT NULL DEFAULT 0,
    created_at_utc TEXT NOT NULL,
    FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS idx_session_app_samples_session_sec
    ON session_app_samples(session_id, second_offset);

CREATE INDEX IF NOT EXISTS idx_session_actions_session
    ON session_actions(session_id);

CREATE INDEX IF NOT EXISTS idx_session_alerts_session
    ON session_alerts(session_id);
