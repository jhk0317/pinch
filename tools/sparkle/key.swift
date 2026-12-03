// Sparkle EdDSA keys without the keychain (docs/RELEASING.md).
//   swift tools/sparkle/key.swift < private-key.txt   prints the public key of a private key (a base64 seed,
//                                                     the format `generate_keys -x` exports)
//   swift tools/sparkle/key.swift new                 prints a throwaway "private public" pair for a test feed
import CryptoKit
import Foundation

if CommandLine.arguments.dropFirst().first == "new" {
    let key = Curve25519.Signing.PrivateKey()
    print(key.rawRepresentation.base64EncodedString(), key.publicKey.rawRepresentation.base64EncodedString())
} else {
    let input = String(decoding: FileHandle.standardInput.readDataToEndOfFile(), as: UTF8.self)
        .trimmingCharacters(in: .whitespacesAndNewlines)
    guard let seed = Data(base64Encoded: input), seed.count == 32,
          let key = try? Curve25519.Signing.PrivateKey(rawRepresentation: seed)
    else {
        FileHandle.standardError.write(Data("not a Sparkle private key (a base64-encoded 32-byte seed)\n".utf8))
        exit(1)
    }
    print(key.publicKey.rawRepresentation.base64EncodedString())
}
