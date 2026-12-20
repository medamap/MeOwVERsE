<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Http;

/**
 * One file a multipart request carried.
 *
 * The value is a bag of facts about the file, and nothing else: the name the sender gave, the
 * media type the sender announced, the number of bytes the sender announced, the path of the
 * temporary file PHP wrote, and the error code of the upload.
 *
 * The tower never believes the name and the media type of the sender: the icon of an account is
 * looked at by its bytes (TOWER-M2 design 5.4), and the extension of the name of the sender says
 * nothing about the format of the image.
 */
final class HttpUploadedFile
{
    /**
     * @param string $name The name of the file, as the sender named it.
     * @param string $type The media type the sender announced.
     * @param int $size The number of bytes the sender announced.
     * @param string $temporaryPath The path of the temporary file PHP wrote.
     * @param int $error The error code of the upload (the constants of PHP).
     */
    public function __construct(
        public readonly string $name,
        public readonly string $type,
        public readonly int $size,
        public readonly string $temporaryPath,
        public readonly int $error = UPLOAD_ERR_OK,
    ) {
    }

    /**
     * Whether the upload itself went through.
     *
     * The tower checks the bytes of the file anyway, but a file that never arrived cannot be
     * read.
     */
    public function arrived(): bool
    {
        return $this->error === UPLOAD_ERR_OK
            && $this->temporaryPath !== ''
            && is_file($this->temporaryPath);
    }

    /**
     * The bytes of the file, or null when the file cannot be read.
     */
    public function bytes(): ?string
    {
        if (!$this->arrived()) {
            return null;
        }
        $bytes = @file_get_contents($this->temporaryPath);
        return $bytes === false ? null : $bytes;
    }
}
