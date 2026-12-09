using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    public struct SignatureResult
    {
        public bool Valid;
        public string Status;
        public string Subject;
        public string ResolvedPath;
        public string Error;

        public override string ToString() => $"status={Status} subject={Subject} path={ResolvedPath} {Error}";
    }

    /// <summary>Checks Authenticode signatures with PowerShell's Get-AuthenticodeSignature.</summary>
    public static class SignatureVerifier
    {
        public static async Task<SignatureResult> CheckAsync(string path, CancellationToken ct = default)
        {
            var literal = path.Replace("'", "''");
            // Resolve symlinks (e.g. WinGet "Links") so we check the real binary.
            var script =
                "$ErrorActionPreference='Stop';" +
                "$p='" + literal + "';" +
                "$i=Get-Item -LiteralPath $p;" +
                "if($i.LinkType){$t=@($i.Target)[0];if(-not [IO.Path]::IsPathRooted($t)){$t=Join-Path $i.DirectoryName $t};$p=$t};" +
                "$s=Get-AuthenticodeSignature -LiteralPath $p;" +
                "Write-Output ('SIG|'+$s.Status+'|'+$s.SignerCertificate.Subject+'|'+$p)";
            var r = await ProcessRunner.RunPowerShellAsync(script, null, System.TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
            var result = new SignatureResult();
            foreach (var line in r.StdOut.Split('\n'))
            {
                var l = line.Trim();
                if (!l.StartsWith("SIG|")) continue;
                var parts = l.Split(new[] { '|' }, 4);
                result.Status = parts.Length > 1 ? parts[1] : "";
                result.Subject = parts.Length > 2 ? parts[2] : "";
                result.ResolvedPath = parts.Length > 3 ? parts[3] : path;
                result.Valid = result.Status == "Valid";
                return result;
            }
            result.Error = r.ToString();
            return result;
        }

        /// <summary>Valid signature whose signer subject contains <paramref name="expectedSigner"/>.</summary>
        public static async Task<(bool ok, SignatureResult result)> VerifyAsync(string path, string expectedSigner, CancellationToken ct = default)
        {
            var r = await CheckAsync(path, ct).ConfigureAwait(false);
            bool ok = r.Valid && r.Subject != null && r.Subject.IndexOf(expectedSigner, System.StringComparison.Ordinal) >= 0;
            AssistantLog.Info($"Signature check for {path}: {(ok ? "OK" : "REJECTED")} ({r})");
            return (ok, r);
        }
    }
}
