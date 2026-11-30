<?php

namespace App\Domain\AgentKit;

use App\Domain\AccessKey\Connector\ConnectorPackager;
use Cube\Utils\Path;

class AgentKitService
{
    public const DIRECTORY = 'Agents';
    public const ARCHIVE_NAME = 'tower-agent-kit.zip';
    public const CONNECTOR_NAME = 'tower-connector.pyz';

    public function __construct(
        protected ConnectorPackager $connector,
    ) {}

    /**
     * @return list<AgentKitFile> The guidelines first, then the skills, by name
     */
    public function files(): array
    {
        $root = Path::relative(self::DIRECTORY);
        $files = [];

        foreach (glob("{$root}/tower_*.md") ?: [] as $file) {
            $content = file_get_contents($file);
            $files[] = new AgentKitFile(basename($file, '.md'), AgentKitFile::KIND_GUIDELINES, basename($file), $this->firstHeadingOf($content), $content);
        }

        foreach (glob("{$root}/skills/tower-*/SKILL.md") ?: [] as $file) {
            $content = file_get_contents($file);
            $name = basename(dirname($file));
            $files[] = new AgentKitFile($name, AgentKitFile::KIND_SKILL, "skills/{$name}/SKILL.md", $this->descriptionOf($content), $content);
        }

        return $files;
    }

    public function find(string $name): ?AgentKitFile
    {
        foreach ($this->files() as $file) {
            if ($file->name === $name)
                return $file;
        }

        return null;
    }

    /**
     * @return string The bytes of a zip holding every file at its path, and the connector when it is built
     */
    public function archive(): string
    {
        $path = tempnam(sys_get_temp_dir(), 'tower-agent-kit');

        try {
            $archive = new \ZipArchive();
            if (true !== $archive->open($path, \ZipArchive::OVERWRITE))
                throw new \RuntimeException('Could not create the agent kit archive');

            foreach ($this->files() as $file)
                $archive->addFromString($file->path, $file->content);
            if ($this->connector->isAvailable())
                $archive->addFile($this->connector->archivePath(), self::CONNECTOR_NAME);
            $archive->close();

            return file_get_contents($path);
        } finally {
            unlink($path);
        }
    }

    private function descriptionOf(string $skill): string
    {
        // The `description:` line of the YAML front matter that opens a skill
        return preg_match('/\A---\R.*?^description:\s*(.+?)\s*$.*?^---$/ms', $skill, $match) ? $match[1] : '';
    }

    private function firstHeadingOf(string $markdown): string
    {
        return preg_match('/^#\s+(.+?)\s*$/m', $markdown, $match) ? $match[1] : '';
    }
}
