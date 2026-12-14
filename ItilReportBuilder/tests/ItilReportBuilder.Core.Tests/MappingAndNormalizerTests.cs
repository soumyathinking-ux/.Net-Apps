using ItilReportBuilder.Core.Mapping;
using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.Core.Tests;

public class ColumnAutoMapperTests
{
    [Fact]
    public void Maps_servicenow_style_headers()
    {
        var table = TestData.Csv(
            "number,opened_at,priority,state,category,assignment_group,business_service,contact_type,u_first_response,resolved_at,closed_at,reopen_count,reassignment_count,made_sla\n" +
            "INC0010001,02/03/2026 10:00:00,2 - High,Resolved,Network,Network Ops,VPN,Phone,02/03/2026 10:10:00,02/03/2026 12:00:00,03/03/2026 12:00:00,0,1,true\n");
        var m = ColumnAutoMapper.Map(table).Mapping;
        Assert.Equal("number", m[TicketField.Id]);
        Assert.Equal("opened_at", m[TicketField.Opened]);
        Assert.Equal("priority", m[TicketField.Priority]);
        Assert.Equal("state", m[TicketField.Status]);
        Assert.Equal("assignment_group", m[TicketField.AssignmentGroup]);
        Assert.Equal("business_service", m[TicketField.Service]);
        Assert.Equal("contact_type", m[TicketField.Channel]);
        Assert.Equal("u_first_response", m[TicketField.Responded]);
        Assert.Equal("resolved_at", m[TicketField.Resolved]);
        Assert.Equal("closed_at", m[TicketField.Closed]);
        Assert.Equal("reopen_count", m[TicketField.ReopenCount]);
        Assert.Equal("reassignment_count", m[TicketField.ReassignmentCount]);
        Assert.Equal("made_sla", m[TicketField.SlaMet]);
        Assert.False(m.SlaColumnIsBreachFlag);
        Assert.Empty(m.MissingRequired());
    }

    [Fact]
    public void Maps_jira_style_headers_and_spots_a_breach_column()
    {
        var table = TestData.Csv(
            "Issue key,Created,Priority,Status,Request type,Team,Component,Source,Resolved,SLA breached\n" +
            "ITS-1,2026-03-02 10:00,High,Done,Access,Identity Team,CRM,Portal,2026-03-02 12:00,No\n");
        var m = ColumnAutoMapper.Map(table).Mapping;
        Assert.Equal("Issue key", m[TicketField.Id]);
        Assert.Equal("Created", m[TicketField.Opened]);
        Assert.Equal("Request type", m[TicketField.Category]);
        Assert.Equal("Team", m[TicketField.AssignmentGroup]);
        Assert.Equal("Component", m[TicketField.Service]);
        Assert.Equal("Source", m[TicketField.Channel]);
        Assert.Equal("SLA breached", m[TicketField.SlaMet]);
        Assert.True(m.SlaColumnIsBreachFlag);
    }

    [Fact]
    public void Leaves_required_fields_unmapped_when_nothing_fits()
    {
        var table = TestData.Csv("Foo,Bar\n1,2\n");
        var m = ColumnAutoMapper.Map(table).Mapping;
        Assert.Contains(TicketField.Id, m.MissingRequired());
        Assert.Contains(TicketField.Opened, m.MissingRequired());
    }

    [Fact]
    public void Does_not_map_a_text_column_as_a_date()
    {
        var table = TestData.Csv("Number,Created by,Opened\nINC1,Alex,2026-03-02 10:00\nINC2,Sam,2026-03-03 10:00\n");
        var m = ColumnAutoMapper.Map(table).Mapping;
        Assert.Equal("Opened", m[TicketField.Opened]);
    }
}

public class TicketNormalizerTests
{
    [Fact]
    public void Skips_rows_without_an_id_or_opened_date_and_later_duplicates()
    {
        var import = TestData.Import(
            """
            Number,Opened,Priority
            INC1,2026-03-02 10:00,P1
            ,2026-03-02 10:00,P1
            INC3,,P2
            INC4,yesterday-ish,P2
            INC1,2026-03-05 10:00,P3
            INC6,2026-03-02 11:00,P3
            """, out _);
        Assert.Equal(6, import.Quality.SourceRows);
        Assert.Equal(2, import.Quality.ImportedRows);
        Assert.Equal(["INC1", "INC6"], import.Tickets.Select(t => t.Id));
        Assert.Equal(Priority.P1, import.Tickets[0].Priority);
        Assert.Equal(4, import.Quality.Issues.Count(i => i.Severity == IssueSeverity.Error)); // no ID, no date, unreadable date, duplicate
    }

    [Fact]
    public void Ignores_a_resolved_time_before_the_opened_time()
    {
        var import = TestData.Import(
            """
            Number,Opened,Priority,Resolved
            INC1,2026-03-02 10:00,P1,2026-03-01 10:00
            """, out _);
        Assert.Null(import.Tickets[0].Resolved);
        Assert.Contains(import.Quality.Issues, i => i.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public void Keeps_tickets_with_an_unknown_priority_and_warns()
    {
        var import = TestData.Import(
            """
            Number,Opened,Priority
            INC1,2026-03-02 10:00,whenever
            """, out _);
        Assert.Equal(Priority.Unknown, import.Tickets.Single().Priority);
        var issue = Assert.Single(import.Quality.Issues);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal([2], issue.ExampleRows);
    }

    [Fact]
    public void Inverts_a_breach_column()
    {
        var import = TestData.Import(
            """
            Number,Opened,Priority,Resolved,SLA breached
            INC1,2026-03-02 10:00,P1,2026-03-02 11:00,No
            INC2,2026-03-02 10:00,P1,2026-03-02 18:00,Yes
            """, out var mapping);
        Assert.True(mapping.SlaColumnIsBreachFlag);
        Assert.True(import.Tickets[0].SlaMetFromFile);
        Assert.False(import.Tickets[1].SlaMetFromFile);
    }

    [Fact]
    public void Infers_status_from_dates_when_there_is_no_status_column()
    {
        var import = TestData.Import(
            """
            Number,Opened,Priority,Resolved
            INC1,2026-03-02 10:00,P1,2026-03-02 11:00
            INC2,2026-03-02 10:00,P1,
            """, out _);
        Assert.Equal(TicketStatus.Resolved, import.Tickets[0].Status);
        Assert.Equal(TicketStatus.Open, import.Tickets[1].Status);
    }
}
