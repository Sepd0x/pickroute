namespace SRT.Core;

// Written by "node tools/data-key.mjs new". The public halves of the keys that sign data updates (base64 SubjectPublicKeyInfo,
// ECDSA P-256): the one in use and, while keys change over, the next. Not the release key (UpdateKey.cs) nor the project config's
// (ConfigKey.cs): a key of its own, kept apart. The private half lives only with the maintainer, never in the repo, on the server or
// in the tests. Empty: this build takes no data update at all and always uses the data it came with.
public static partial class DataUpdate
{
    public static readonly string[] PublicKeys = ["MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEwdjp80OV+FF04eqNu6OZ26AaDbaXFDArnu2Mfb8J8n7kmNhgWp2RbcoD+/bfSugm124BVHv3vRjTgAfZ/HEsrQ=="];
}
