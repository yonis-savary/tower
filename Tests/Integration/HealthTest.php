<?php

namespace Tests\Integration;

use App\Domain\Release\DegradedMode;
use Cube\Env\Storage;
use Cube\Security\Authentication;
use Cube\Test\CubeTestCase;

class HealthTest extends CubeTestCase
{
    protected function setUp(): void
    {
        parent::setUp();
        Authentication::getInstance()->logout();
    }

    protected function tearDown(): void
    {
        if (Storage::getInstance()->isFile(DegradedMode::FILE))
            Storage::getInstance()->unlink(DegradedMode::FILE);
        parent::tearDown();
    }

    public function testHealthAnswersWithoutSession()
    {
        $this->assertSame(['status' => 'ok'], $this->get('/api/health')->assertOk()->json());
    }

    public function testReleaseTellsTheDegradedMode()
    {
        $this->get('/api/release')->assertUnauthorized();
        $this->postJson('/api/auth/register', ['email' => 'alice@example.com', 'password' => 'correct horse battery'])->assertCreated();

        $this->assertSame(['degraded' => false, 'since' => '', 'failing' => ''], $this->get('/api/release')->assertOk()->json());

        Storage::getInstance()->write(DegradedMode::FILE, '{"since": "2026-12-01T17:13:25+00:00", "state": "rolled_back", "failing": "500"}');
        $this->assertSame(['degraded' => true, 'since' => '2026-12-01T17:13:25+00:00', 'failing' => '500'], $this->get('/api/release')->assertOk()->json());
    }
}
