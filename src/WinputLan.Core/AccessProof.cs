using System;
using System.Linq;
using System.Text;

namespace WinputLan.Core
{
    // Transcript of a trusted reconnection. Its bytes are part of the protocol shared with older versions: do not change them.
    public static class AccessProof
    {
        public static byte[] CanonicalTranscript(string controllerId, string targetId, string controllerFingerprint, string targetFingerprint, byte[] controllerNonce, byte[] targetNonce)
        {
            if (controllerNonce == null || targetNonce == null || controllerNonce.Length != 32 || targetNonce.Length != 32) throw new ArgumentException("Access nonces must be 32 bytes.");
            var values = new[] { controllerId, targetId, controllerFingerprint, targetFingerprint };
            if (values.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Access transcript is incomplete.");
            return Encoding.UTF8.GetBytes("winput-lan/access-proof/v2\n" + controllerId + "\n" + targetId + "\n" + controllerFingerprint + "\n" + targetFingerprint + "\n" + Convert.ToBase64String(controllerNonce) + "\n" + Convert.ToBase64String(targetNonce) + "\n");
        }
    }
}
