from collections import deque


MINIMUM_STATE_TIME = 0.018
MAX_HISTORY_AGE = 0.072
MAX_PENDING_CHANGES = 4
NEUTRAL_REPORT = (0, 2048, 2048, 2048, 2048)


class ButtonOutput:
    """Keep rapid press and release transitions visible to a polling game."""

    def __init__(self, submit, loop, mapped_buttons):
        self.submit = submit
        self.loop = loop
        self.mapped_buttons = mapped_buttons
        self.pending = deque()
        self.changed_at = {}
        self.visible = 0
        self.last_capture = None
        self.last_delivery = None
        self.latest = NEUTRAL_REPORT
        self.timer = None

    def receive(self, report):
        """Queue actual button changes and forward the latest stick positions."""
        buttons = report[0] & self.mapped_buttons
        previous = self.latest[0]
        self.latest = (buttons, *report[1:])
        if buttons != previous:
            if len(self.pending) >= MAX_PENDING_CHANGES:
                self._keep_latest()
            else:
                self.pending.append((buttons, self.loop.time()))
        self._flush()
        self.submit((self.visible, *self.latest[1:]))

    def _keep_latest(self):
        self.pending.clear()
        if self.latest[0] != self.visible:
            self.pending.append((self.latest[0], self.loop.time()))

    def _flush(self):
        if self.timer is not None:
            self.timer.cancel()
            self.timer = None
        while self.pending:
            buttons, captured = self.pending[0]
            now = self.loop.time()
            expiry = captured + MAX_HISTORY_AGE
            if now >= expiry:
                self._keep_latest()
                continue
            changed = self.visible ^ buttons
            # A new press can go out immediately. Reversals of a recent
            # transition wait until the game has had a chance to see it.
            due = max((time + MINIMUM_STATE_TIME
                       for bit, time in self.changed_at.items() if changed & bit),
                      default=now)
            if self.last_delivery is not None and captured < self.last_delivery:
                due = max(due, self.last_delivery + captured - self.last_capture)
            if now < due:
                self.timer = self.loop.call_at(min(due, expiry), self._flush)
                return
            self.pending.popleft()
            self.submit((buttons, *self.latest[1:]))
            self.visible = buttons
            delivered = self.loop.time()
            self.last_capture = captured
            self.last_delivery = delivered
            while changed:
                bit = changed & -changed
                self.changed_at[bit] = delivered
                changed ^= bit

    def close(self):
        """Discard queued transitions before resetting or leaving the session."""
        if self.timer is not None:
            self.timer.cancel()
            self.timer = None
        self.pending.clear()
