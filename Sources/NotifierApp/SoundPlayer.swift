import AVFoundation
import NotifierCore

/// Plays one random rendered variant of a sound (spec §5.6).
@MainActor
final class SoundPlayer {
    private let soundsDirectory: URL
    private var players: [URL: AVAudioPlayer] = [:]

    init(soundsDirectory: URL) {
        self.soundsDirectory = soundsDirectory
    }

    func play(_ kind: AlertKind, soundID: String, volume: Double) {
        let id = SoundCatalog.option(for: soundID)?.id ?? SoundCatalog.defaultID
        guard let url = SoundCatalog.variants(id: id, kind: kind, in: soundsDirectory).randomElement() else { return }
        let player: AVAudioPlayer
        if let cached = players[url] {
            player = cached
        } else if let created = try? AVAudioPlayer(contentsOf: url) {
            created.prepareToPlay()
            players[url] = created
            player = created
        } else {
            return
        }
        player.volume = Float(max(0, min(1, volume)))
        player.currentTime = 0
        player.play()
    }

    func preview(soundID: String, kind: AlertKind, volume: Double) {
        play(kind, soundID: soundID, volume: volume)
    }
}
