namespace SRT.Core;

// Written by "node tools/config-key.mjs new". The public half of the key that signs the project config (base64 SubjectPublicKeyInfo,
// ECDSA P-256). Not the release key (UpdateKey.cs): a different key, kept apart. The private half lives only with the maintainer, never
// in the repo or on the server. Empty: this build takes no project config at all, so nothing is ever turned off by it.
public sealed partial class RemoteConfig
{
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEhr/mExjskLhB1mq39rDUwEXXXL0LSIiMSlTyE9P7WP9b7b26Nh2Qhb9zqY988ecXb3WQyTLVMBh+0Ape9/D3WA==";
}
