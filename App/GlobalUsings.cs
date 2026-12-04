global using static Cube.Helpers.EnvironmentHelpers;
global using static Cube.Helpers.InjectorHelpers;
// The model of the `task` table would otherwise hide the Task of every async method importing App.Models
global using Task = System.Threading.Tasks.Task;
global using TaskModel = App.Models.Task;
global using static App.Helpers.WorkspaceHelpers;
