<?php

namespace App\Domain\Account;

use App\Domain\Workspace\WorkspaceService;
use App\Models\User;

class UserRegistration
{
    public function __construct(
        protected WorkspaceService $workspaces,
    ) {}

    /**
     * Create a user with their default workspace.
     *
     * @return ?User `null` when the email is already taken
     */
    public function register(string $email, #[\SensitiveParameter] string $password): ?User
    {
        if ($this->emailIsTaken($email))
            return null;

        try {
            $user = (new User([
                'email' => $email,
                'password_hash' => password_hash($password, PASSWORD_DEFAULT),
                'created_at' => new \DateTimeImmutable(),
            ]))->save();
        } catch (\PDOException $exception) {
            // Two simultaneous registrations : the unique index refused the second one
            if ($this->emailIsTaken($email))
                return null;

            throw $exception;
        }

        $this->workspaces->createDefault($user);

        return $user;
    }

    private function emailIsTaken(string $email): bool
    {
        return User::existsWhere(['email' => $email]);
    }
}
