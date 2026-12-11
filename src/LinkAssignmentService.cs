using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RevitLinkWorksets
{
    internal sealed class LinkSnapshot
    {
        internal LinkSnapshot(RevitLinkType type, bool loaded, IEnumerable<RevitLinkInstance> instances)
        {
            TypeId = type.Id;
            Name = type.Name;
            Loaded = loaded;
            TypeWorkset = LinkAssignmentService.ReadTypeWorkset(type);
            Instances = instances.ToDictionary(instance => instance.Id, instance => instance.WorksetId.IntegerValue);
        }

        internal ElementId TypeId { get; }
        internal string Name { get; }
        internal bool Loaded { get; }
        internal int TypeWorkset { get; }
        internal IReadOnlyDictionary<ElementId, int> Instances { get; }
    }

    internal sealed class WorksetOption
    {
        internal WorksetOption(Workset workset)
        {
            Id = workset.Id.IntegerValue;
            Name = workset.Name;
            IsOpen = workset.IsOpen;
        }

        internal int Id { get; }
        internal string Name { get; }
        internal bool IsOpen { get; }
    }

    internal sealed class AssignmentRequest
    {
        internal AssignmentRequest(LinkSnapshot link, string target)
        {
            Link = link;
            Target = target;
        }

        internal LinkSnapshot Link { get; }
        internal string Target { get; }
    }

    internal sealed class AssignmentReport
    {
        internal int Types { get; set; }
        internal int Instances { get; set; }
        internal int Created { get; set; }
        internal int Failed { get; set; }
        internal IList<string> Details { get; } = new List<string>();
    }

    internal static class LinkAssignmentService
    {
        internal static List<LinkSnapshot> ReadLinks(Document document)
        {
            using (var instances = new FilteredElementCollector(document))
            using (var types = new FilteredElementCollector(document))
            {
                var byType = instances.OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                    .ToLookup(instance => instance.GetTypeId());
                return types.OfClass(typeof(RevitLinkType)).Cast<RevitLinkType>()
                    .Where(type => !type.IsNestedLink)
                    .Select(type => new LinkSnapshot(type, RevitLinkType.IsLoaded(document, type.Id), byType[type.Id]))
                    .OrderBy(link => link.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(link => link.TypeId.ToString(), StringComparer.Ordinal).ToList();
            }
        }

        internal static List<WorksetOption> ReadWorksets(Document document, bool userOnly)
        {
            using (var collector = new FilteredWorksetCollector(document))
            {
                if (userOnly)
                    collector.OfKind(WorksetKind.UserWorkset);
                return collector.Select(workset => new WorksetOption(workset))
                    .OrderBy(workset => workset.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }

        internal static AssignmentReport Apply(Document document, IReadOnlyList<AssignmentRequest> requests)
        {
            var report = new AssignmentReport();
            var worksets = ReadWorksets(document, true)
                .ToDictionary(workset => workset.Name, workset => workset.Id, StringComparer.OrdinalIgnoreCase);
            var currentLinks = ReadLinks(document).ToDictionary(link => link.TypeId);
            using (var group = new TransactionGroup(document, AssignLinkWorksetsCommand.Title))
            {
                if (group.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit не начал группу транзакций.");

                foreach (AssignmentRequest request in requests)
                {
                    try
                    {
                        if (!currentLinks.TryGetValue(request.Link.TypeId, out LinkSnapshot current) ||
                            !SameAssignments(request.Link, current))
                            throw new InvalidOperationException("Связь или её назначения изменились. Обновите предварительный просмотр.");

                        bool exists = worksets.TryGetValue(request.Target, out int targetId);
                        var type = document.GetElement(current.TypeId) as RevitLinkType;
                        if (type == null || type.IsNestedLink)
                            throw new InvalidOperationException("Прямая связь больше недоступна.");

                        bool changeType = !exists || ReadTypeWorkset(type) != targetId;
                        var instancesToChange = new List<RevitLinkInstance>();
                        foreach (ElementId id in current.Instances.Keys)
                        {
                            var instance = document.GetElement(id) as RevitLinkInstance;
                            if (instance == null || !instance.GetTypeId().Equals(type.Id))
                                throw new InvalidOperationException($"Экземпляр {id} больше недоступен.");
                            if (!exists || instance.WorksetId.IntegerValue != targetId)
                                instancesToChange.Add(instance);
                        }

                        if (!changeType && instancesToChange.Count == 0)
                        {
                            report.Details.Add($"{current.Name} — уже в наборе «{request.Target}».");
                            continue;
                        }

                        targetId = ApplyLink(document, request, type, changeType, instancesToChange, exists, targetId);

                        if (!exists)
                        {
                            worksets.Add(request.Target, targetId);
                            report.Created++;
                        }
                        report.Types += changeType ? 1 : 0;
                        report.Instances += instancesToChange.Count;
                        string created = exists ? "" : " Создан рабочий набор.";
                        string typeResult = changeType ? "Набор типоразмера изменён и проверен." : "Типоразмер уже в этом наборе.";
                        report.Details.Add($"{current.Name} → «{request.Target}». {typeResult} Изменено экземпляров — {instancesToChange.Count}.{created}");
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                    {
                        throw;
                    }
                    catch (Exception exception) when (exception is Autodesk.Revit.Exceptions.ApplicationException ||
                        exception is ArgumentException || exception is InvalidOperationException)
                    {
                        report.Failed++;
                        report.Details.Add($"{request.Link.Name} — пропущено. {exception.Message}");
                    }
                }

                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit откатил группу назначений.");
            }

            return report;
        }

        internal static int ReadTypeWorkset(RevitLinkType type)
        {
            Parameter parameter = type.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
            return parameter?.StorageType == StorageType.Integer
                ? parameter.AsInteger()
                : WorksetId.InvalidWorksetId.IntegerValue;
        }

        private static int ApplyLink(Document document, AssignmentRequest request, RevitLinkType type, bool changeType,
            IReadOnlyList<RevitLinkInstance> instancesToChange, bool exists, int targetId)
        {
            using (var linkGroup = new TransactionGroup(document, "Назначить рабочий набор связи"))
            {
                if (linkGroup.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit не начал изменение рабочей привязки связи.");

                if (instancesToChange.Count > 0)
                {
                    CommitAssignment(document, "Рабочие наборы экземпляров связи", () =>
                    {
                        if (!exists)
                        {
                            targetId = CreateWorkset(document, request.Target);
                            exists = true;
                        }
                        foreach (RevitLinkInstance instance in instancesToChange)
                            SetWorkset(instance, targetId, "экземпляра");
                    });
                }

                if (changeType)
                {
                    CommitAssignment(document, "Рабочий набор типоразмера связи", () =>
                    {
                        if (!exists)
                            targetId = CreateWorkset(document, request.Target);
                        SetWorkset(type, targetId, "типоразмера");
                    });
                }

                VerifyTypeWorkset(document, request.Link.TypeId, targetId, request.Target);
                foreach (ElementId id in request.Link.Instances.Keys)
                {
                    if (document.GetElement(id)?.WorksetId.IntegerValue != targetId)
                        throw new InvalidOperationException($"Рабочий набор экземпляра {id} после транзакции отличается от «{request.Target}».");
                }

                if (linkGroup.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit откатил изменения для связи.");
            }

            return targetId;
        }

        private static int CreateWorkset(Document document, string name)
        {
            if (!WorksetTable.IsWorksetNameUnique(document, name))
                throw new InvalidOperationException("Такое имя уже занято. Выберите пользовательский рабочий набор.");
            return Workset.Create(document, name).Id.IntegerValue;
        }

        private static void VerifyTypeWorkset(Document document, ElementId typeId, int targetId, string target)
        {
            var type = document.GetElement(typeId) as RevitLinkType;
            if (type != null && ReadTypeWorkset(type) == targetId)
                return;

            string actual = type?.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM)?.AsValueString();
            throw new InvalidOperationException($"Поле «Рабочий набор» типоразмера {typeId} после транзакции — " +
                $"«{actual ?? "недоступно"}». Ожидалось «{target}».");
        }

        private static void CommitAssignment(Document document, string name, Action change)
        {
            using (var transaction = new Transaction(document, name))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException($"Revit не начал транзакцию «{name}».");

                var failures = new AssignmentFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetFailuresPreprocessor(failures).SetClearAfterRollback(true).SetForcedModalHandling(true));
                try
                {
                    change();
                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException(failures.Description ?? $"Revit откатил транзакцию «{name}».");
                }
                catch
                {
                    if (transaction.GetStatus() == TransactionStatus.Started)
                        transaction.RollBack();
                    throw;
                }
            }
        }

        private static bool SameAssignments(LinkSnapshot previous, LinkSnapshot current)
        {
            return previous.TypeWorkset == current.TypeWorkset && previous.Instances.Count == current.Instances.Count &&
                previous.Instances.All(pair => current.Instances.TryGetValue(pair.Key, out int workset) && workset == pair.Value);
        }

        private static void SetWorkset(Element element, int workset, string elementKind)
        {
            if (!element.GroupId.Equals(ElementId.InvalidElementId))
                throw new InvalidOperationException($"Элемент {element.Id} входит в группу Revit.");

            Parameter parameter = element.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
            if (parameter == null || parameter.IsReadOnly || parameter.StorageType != StorageType.Integer)
                throw new InvalidOperationException($"Поле «Рабочий набор» {elementKind} {element.Id} недоступно для записи.");
            if (!parameter.Set(workset) && parameter.AsInteger() != workset)
                throw new InvalidOperationException($"Revit отклонил изменение рабочего набора {elementKind} {element.Id}.");
        }

        private sealed class AssignmentFailures : IFailuresPreprocessor
        {
            internal string Description { get; private set; }

            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var errors = accessor.GetFailureMessages().Where(failure => failure.GetSeverity() != FailureSeverity.Warning)
                    .Select(failure => failure.GetDescriptionText()).Distinct().ToList();
                if (errors.Count == 0)
                    return FailureProcessingResult.Continue;

                Description = string.Join(" ", errors);
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }
    }
}
