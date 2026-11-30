<?php

namespace Tests\Integration;

use App\Domain\AccessKey\Connector\ConnectorConfiguration;
use App\Session\SelectedWorkspace;
use Cube\Env\Configuration;
use Cube\Security\Authentication;
use Cube\Test\CubeTestCase;

class AgentKitTest extends CubeTestCase
{
    protected function setUp(): void
    {
        parent::setUp();
        Authentication::getInstance()->logout();
        SelectedWorkspace::unset();
    }

    private function register(): void
    {
        $this->postJson('/api/auth/register', ['email' => 'alice@example.com', 'password' => 'correct horse battery'])->assertCreated();
    }

    public function testOnlyTheArchiveIsReachableWithoutASession()
    {
        $this->get('/api/agent-kit')->assertUnauthorized();
        $this->get('/api/agent-kit/files/tower_guidelines')->assertUnauthorized();
        $this->get('/api/agent-kit/archive')->assertOk();
    }

    public function testEveryFileIsPrefixedAndDescribed()
    {
        $this->register();
        $files = $this->get('/api/agent-kit')->assertOk()->json();

        $this->assertSame(['tower_guidelines', 'tower-beacons'], array_column($files, 'name'));
        $this->assertSame(['guidelines', 'skill'], array_column($files, 'kind'));
        $this->assertSame(['tower_guidelines.md', 'skills/tower-beacons/SKILL.md'], array_column($files, 'path'));
        foreach ($files as $file)
            $this->assertNotSame('', $file['description'], "{$file['name']} has no description");
    }

    public function testAFileIsReadByItsName()
    {
        $this->register();

        $skill = $this->get('/api/agent-kit/files/tower-beacons')->assertOk();
        $this->assertStringStartsWith("---\nname: tower-beacons\n", $skill->body());
        $this->get('/api/agent-kit/files/unknown')->assertNotFound();
        $this->get('/api/agent-kit/files/..')->assertNotFound();
    }

    public function testTheArchiveHoldsTheFilesAndTheConnector()
    {
        $this->register();
        $connector = tempnam(sys_get_temp_dir(), 'pyz');
        file_put_contents($connector, 'connector-bytes');

        try {
            Configuration::getInstance()->add(new ConnectorConfiguration(archivePath: $connector));
            $zip = tempnam(sys_get_temp_dir(), 'kit');
            file_put_contents($zip, $this->get('/api/agent-kit/archive')->assertOk()->body());

            $archive = new \ZipArchive();
            $archive->open($zip);
            $names = array_map(fn (int $index) => $archive->getNameIndex($index), range(0, $archive->numFiles - 1));
            $this->assertEqualsCanonicalizing(['tower_guidelines.md', 'skills/tower-beacons/SKILL.md', 'tower-connector.pyz'], $names);
            $this->assertSame('connector-bytes', $archive->getFromName('tower-connector.pyz'));
            $archive->close();
            unlink($zip);
        } finally {
            Configuration::getInstance()->add(new ConnectorConfiguration());
            unlink($connector);
        }
    }
}
