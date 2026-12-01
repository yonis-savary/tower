<?php

use Cube\Data\Database\Database;
use Cube\Data\Database\Migration\Migration;
use Cube\Data\Database\Migration\Plan;
use Cube\Data\Models\ModelField;

// Documents a member writes (history details, live handler settings and next events) stay text : a JSON column reorders their keys and reads {} back as []
return new class extends Migration
{
    private const COLUMNS = [
        ['access_key', 'listen', false, 1000],
        ['beacon', 'receive_workspace', true, 2500],
        ['doc_page', 'tags', false, 1000],
        ['doc_page_version', 'tags', false, 1000],
        ['integration', 'settings', false, null],
        ['jira_profile', 'columns', false, null],
        ['jira_profile', 'done_statuses', false, null],
        ['live_handler', 'listen', false, 2500],
        ['live_handler_version', 'listen', false, 2500],
        ['notification_rule', 'listen', false, 2500],
        ['webhook', 'events', false, 2500],
        ['workspace', 'sections', true, 255],
    ];

    public function up(Plan $plan, Database $database)
    {
        foreach (self::COLUMNS as [$table, $column, $nullable])
            $plan->alterColumn($table, $column, $this->nullability(ModelField::json($column), $nullable));
    }

    public function down(Plan $plan, Database $database)
    {
        foreach (self::COLUMNS as [$table, $column, $nullable, $length]) {
            $field = ModelField::string($column, $length);
            $plan->alterColumn($table, $column, $this->nullability($field, $nullable));
        }
        $plan->alterColumn('access_key', 'listen', ModelField::string('listen', 1000)->notNull()->default('["*"]'));
    }

    private function nullability(ModelField $field, bool $nullable): ModelField
    {
        return $nullable ? $field->nullable() : $field->notNull();
    }
};
