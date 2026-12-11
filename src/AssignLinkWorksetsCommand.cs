using System;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitLinkWorksets
{
    [Transaction(TransactionMode.Manual)]
    public sealed class AssignLinkWorksetsCommand : IExternalCommand
    {
        internal const string Title = "Распределить связи по рабочим наборам";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIApplication application = commandData.Application;
            Document document = application.ActiveUIDocument?.Document;
            if (document == null || document.IsFamilyDocument || document.IsLinked || document.IsReadOnly)
            {
                TaskDialog.Show(Title, "Откройте редактируемый проект Revit.");
                return Result.Cancelled;
            }

            if (!document.IsWorkshared)
            {
                TaskDialog.Show(Title, "Для распределения связей в проекте нужна включённая совместная работа.");
                return Result.Cancelled;
            }

            try
            {
                var links = LinkAssignmentService.ReadLinks(document);
                if (links.Count == 0)
                {
                    TaskDialog.Show(Title, "В проекте нет прямых связей Revit.");
                    return Result.Cancelled;
                }

                var currentWorksets = LinkAssignmentService.ReadWorksets(document, false);
                var targets = LinkAssignmentService.ReadWorksets(document, true);
                var suggestions = WorksetNaming.Suggest(links.Select(link => link.Name).ToList(),
                    targets.Select(workset => workset.Name));
                var window = new AssignmentWindow(links, currentWorksets, targets, suggestions);
                new WindowInteropHelper(window).Owner = application.MainWindowHandle;
                if (window.ShowDialog() != true)
                    return Result.Cancelled;

                AssignmentReport report = LinkAssignmentService.Apply(document, window.Requests);
                AssignmentWindow.ShowReport(application.MainWindowHandle, report);
                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                message = $"Не удалось распределить связи. {exception.Message}";
                return Result.Failed;
            }
        }
    }
}
