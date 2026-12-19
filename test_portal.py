import json
import tempfile
import time
import unittest
from unittest.mock import patch

import portal
from sanctuary import Instance, PortalError, discover, decode


class Contract(unittest.TestCase):
    def test_protocol(self):
        sample = dict(schema=1, version="test", command="status", ok=True,
                      code="running", playable=False, extra=42)
        def parse(**changes):
            return decode(json.dumps(sample | changes), "status", ("running",), 0)
        self.assertEqual(parse()["extra"], 42)
        for change in [{"schema": 2}, {"schema": True}, {"command": "doctor"},
                       {"ok": 1}, {"playable": True}, {"code": "started"}]:
            with self.assertRaises(PortalError):
                parse(**change)
        for line in (b"", b"invalid", b"{}", b"[]"):
            with self.assertRaises(PortalError):
                decode(line, "start", ("started",))


@unittest.skipUnless(discover(), "Build the management CLI for integration tests")
class Integration(unittest.TestCase):
    def setUp(self):
        storage = tempfile.TemporaryDirectory(prefix="portal test ")
        self.addCleanup(storage.cleanup)
        self.cli = Instance(discover(), storage.name)
        self.addCleanup(self.cli.abort)

    def test_supervision(self):
        cli = self.cli
        self.assertEqual(cli.run("doctor")["code"], "setup_required")
        cli.run("setup")
        cli.run("setup")
        cli.start()
        second = Instance(cli.exe, cli.data)
        self.addCleanup(second.abort)
        with self.assertRaisesRegex(PortalError, "already_running"):
            second.start()
        self.assertEqual(cli.run("status")["code"], "running")
        cli.stop()
        self.assertEqual(cli.run("doctor")["code"], "stopped")
        cli.start()
        cli.child.kill()
        with self.assertRaisesRegex(PortalError, "Lost"):
            cli.poll(wait=True)
        cli.start()
        cli.stop()

    def test_window(self):
        root = portal.tk.Tk()
        root.withdraw()
        self.addCleanup(lambda: root.destroy() if portal.tk._default_root is root else None)
        with patch.object(portal, "selected", return_value=self.cli.exe), \
                patch.object(portal, "Instance", return_value=self.cli):
            app = portal.Portal(root)
        self.addCleanup(app.pool.shutdown)

        def settle():
            deadline = time.monotonic() + 10
            while app.job is not None:
                root.update()
                self.assertLess(time.monotonic(), deadline)
                time.sleep(.01)
            self.assertTrue(app.play.instate(["disabled"]))
            self.assertEqual(app.notice.cget("text"), "")

        settle()
        self.assertEqual(app.state, "setup_required")
        app.setup.invoke()
        settle()
        app.start.invoke()
        settle()
        self.assertEqual(app.state, "running")
        for button, cell in [(app.marker, "[5, 1]"), (app.walk, "[3, 0]")]:
            button.invoke()
            settle()
            self.assertIn(cell, app.result.cget("text"))
            self.assertEqual(app.state, "running")
        app.stop.invoke()
        settle()
        self.assertEqual(app.state, "stopped")
        app.start.invoke()
        settle()
        root.after(5000, root.quit)
        app.close()
        root.mainloop()
        self.assertIsNone(self.cli.child)
        self.assertEqual(self.cli.run("status")["code"], "stopped")
