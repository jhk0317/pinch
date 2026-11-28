import Foundation

func fixture(_ name: String) throws -> Data {
    let url = Bundle.module.resourceURL!
        .appendingPathComponent("Fixtures")
        .appendingPathComponent(name)
    return try Data(contentsOf: url)
}
