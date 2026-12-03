import subprocess
import tempfile
import unittest
from pathlib import Path


SCRIPT = Path(__file__).resolve().with_name("Get-WindowsReleaseVersion.ps1")


class ReleaseTags(unittest.TestCase):
    def test_main_ancestry_and_semantic_precedence(self):
        with tempfile.TemporaryDirectory() as temp:
            def git(*args):
                return subprocess.check_output(
                    ["git", "-c", "user.name=Release fixture", "-c", "user.email=fixture@example.invalid",
                     "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false", *args],
                    cwd=temp, text=True).strip()

            def release(tag, commit, package_floor="0.1.18"):
                return subprocess.run(["pwsh", "-NoProfile", "-File", str(SCRIPT), "-Tag", tag, "-Commit", commit,
                                       "-PackageFloor", package_floor],
                                      cwd=temp, capture_output=True, text=True)

            git("init", "-q", "-b", "main")
            git("commit", "-q", "--allow-empty", "-m", "main")
            commit = git("rev-parse", "HEAD")
            git("update-ref", "refs/remotes/origin/main", commit)
            git("tag", "v0.3.0-beta.2")
            git("tag", "-a", "v0.3.0-beta.10", "-m", "version")
            self.assertEqual(release("v0.3.0-beta.10", commit).stdout.strip(), "0.3.0-beta.10")
            self.assertNotEqual(release("v0.3.0-beta.10", commit, "0.3.0").returncode, 0)
            self.assertEqual(release("v0.3.0-beta.10", commit, "0.3.0-beta.10").returncode, 0)
            catalog = Path(temp, "catalog.ps1")
            catalog.write_text("""
param($Script, $Commit, $OtherVersion)
function Invoke-RestMethod($Uri, $TimeoutSec) {
    if ($Uri -like '*/index.json') {
        return @{ resources = @(@{ '@type' = 'SearchQueryService/3.5.0'; '@id' = 'https://catalog.invalid/search' }) }
    }
    $packages = foreach ($id in 'CanDoItAll.IPFS', 'CanDoItAll.IPFS.Engine', 'CanDoItAll.IPFSBridge') {
        $version = if ($id -eq 'CanDoItAll.IPFSBridge') { $OtherVersion } else { '0.42.0' }
        @{ id = $id; owners = @('fyziktom'); versions = @(@{version = $version}) }
    }
    return @{ data = $packages; totalHits = $packages.Count }
}
& $Script -Tag 'v0.3.0-beta.10' -Commit $Commit
""", encoding="utf-8")
            for other_version, accepted in (("0.2.9", True), ("0.3.1-beta.1", False)):
                with self.subTest(other_package_version=other_version):
                    checked = subprocess.run(
                        ["pwsh", "-NoProfile", "-File", str(catalog), str(SCRIPT), commit, other_version],
                        cwd=temp, capture_output=True, text=True)
                    self.assertEqual(checked.returncode == 0, accepted, checked.stderr)
                    if not accepted:
                        self.assertIn(other_version, checked.stderr)
            for tag in ("v0.3.0-beta.2", "v0.1.18", "v01.2.3", "v0.3.0-beta.01", "v0.3.0+build"):
                with self.subTest(tag=tag):
                    self.assertNotEqual(release(tag, commit).returncode, 0)
            git("checkout", "-q", "-b", "side")
            git("commit", "-q", "--allow-empty", "-m", "unmerged")
            git("tag", "v9.0.0")
            self.assertNotEqual(release("v9.0.0", git("rev-parse", "HEAD")).returncode, 0)
            self.assertNotEqual(release("v0.3.0-beta.10", git("rev-parse", "HEAD")).returncode, 0)
            git("tag", "v0.3.0", commit)
            self.assertEqual(release("v0.3.0", commit).stdout.strip(), "0.3.0")
            self.assertNotEqual(release("v0.3.0-beta.10", commit).returncode, 0)


if __name__ == "__main__":
    unittest.main()
