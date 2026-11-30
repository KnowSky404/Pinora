# Pinora

[简体中文](README.md) · **English**

Pinora is a local screenshot tool for Windows and macOS with region capture, annotation, always-on-top pinned images, and offline text recognition.

## Downloads

See [GitHub Releases](https://github.com/KnowSky404/Pinora/releases) for available installers, supported platforms, and preview status.

## Screenshots and privacy

Pinora uses the system's local OCR by default. Choosing remote OCR or Upload to image host sends the current image to the service you configured. If you make remote OCR the default, regular OCR actions also send the image. The model test sends a built-in sample image. MicroBin uploads can be accessed through the generated link, and the service determines how long it retains the data.

When reporting an issue, use a synthetic image to reproduce it and remove account details, credentials, and private links from screenshots and logs.

## Documentation

The linked guides are in Chinese.

- [Usage and issue reporting](docs/specs/capture-user-flow.md)
- [Development and builds](docs/development.md)
- [Features and specifications](docs/specs/README.md)

## License

Pinora's own source code is licensed under the [AGPL-3.0-only](LICENSE). See [COPYRIGHT](COPYRIGHT) for third-party license notices.
