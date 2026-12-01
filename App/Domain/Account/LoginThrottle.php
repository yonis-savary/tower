<?php

namespace App\Domain\Account;

/**
 * Refuses login attempts after too many failures : on one account from one address, and from one
 * address whatever the account, which slows down guessing across many accounts.
 */
class LoginThrottle
{
    public function __construct(
        protected LoginAccountRateLimiter $accounts,
        protected LoginAddressRateLimiter $addresses,
    ) {}

    /**
     * @return float seconds before a login may be tried again, 0 when it already may
     */
    public function blockedFor(string $email, ?string $address): float
    {
        return max(
            $this->accounts->availableIn($this->accountKey($email, $address)),
            $this->addresses->availableIn($this->addressKey($address)),
        );
    }

    public function failed(string $email, ?string $address): void
    {
        $this->accounts->attempt($this->accountKey($email, $address));
        $this->addresses->attempt($this->addressKey($address));
    }

    public function succeeded(string $email, ?string $address): void
    {
        $this->accounts->clear($this->accountKey($email, $address));
    }

    private function accountKey(string $email, ?string $address): string
    {
        return hash('sha256', mb_strtolower(trim($email)).'|'.$address);
    }

    private function addressKey(?string $address): string
    {
        return hash('sha256', (string) $address);
    }
}
